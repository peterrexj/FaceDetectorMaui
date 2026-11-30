using FaceVault.Core.Data;
using FaceVault.Core.Data.Entities;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

/// <summary>Matching, clustering and every user correction (name / merge / reject / confirm).</summary>
public sealed class PersonService(
    FaceRepository faces, PersonRepository persons, IFaceMatcher matcher, IFaceClusterer clusterer,
    IFaceEmbedder embedder, RecognitionOptions options)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public event Action? PeopleChanged;

    public Task NotifyChangedAsync() { PeopleChanged?.Invoke(); return Task.CompletedTask; }

    /// <summary>Match all unassigned faces against known people (after the user taught new names).</summary>
    public async Task<int> ReassignUnknownAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var unassigned = await faces.GetUnassignedWithEmbeddingAsync(embedder.ModelVersion, options.MinQuality);
            return await AssignToExistingCoreAsync(unassigned);
        }
        finally { _gate.Release(); }
    }

    // ---- prototypes ------------------------------------------------------------------------

    private async Task<List<PersonPrototypes>> LoadPrototypesAsync()
    {
        var result = new List<PersonPrototypes>();
        foreach (var p in await persons.GetAllAsync())
        {
            var links = await persons.GetLinksAsync(p.Id);
            var live = links.Where(l => l.State != (int)FaceAssignmentState.UserRejected)
                            .ToDictionary(l => l.FaceId);
            var rejected = links.Where(l => l.State == (int)FaceAssignmentState.UserRejected).Select(l => l.FaceId).ToHashSet();
            var fs = (await faces.GetByIdsAsync(live.Keys))
                .Where(f => f.Embedding != null && f.EmbeddingModelVersion == embedder.ModelVersion)
                .OrderByDescending(f => live[f.Id].IsConfirmed).ThenByDescending(f => f.QualityScore).ToList();
            result.Add(new PersonPrototypes(p.Id, SelectPrototypes(fs), rejected));
        }
        return result;
    }

    /// <summary>Greedy diverse selection so a person keeps several distinct appearances, not one average.</summary>
    private List<float[]> SelectPrototypes(List<FaceEntity> ordered)
    {
        var chosen = new List<float[]>();
        foreach (var f in ordered)
        {
            var e = VectorMath.FromBytes(f.Embedding!);
            if (chosen.Count < 2 || chosen.All(c => VectorMath.Dot(c, e) < options.PrototypeDiversity)) chosen.Add(e);
            if (chosen.Count >= options.MaxPrototypesPerPerson) break;
        }
        return chosen;
    }

    // ---- assignment ------------------------------------------------------------------------

    /// <summary>Attach freshly embedded faces to existing people when evidence is strong.</summary>
    public async Task<int> AssignToExistingAsync(IEnumerable<FaceEntity> newFaces)
    {
        await _gate.WaitAsync();
        try { return await AssignToExistingCoreAsync(newFaces.ToList()); }
        finally { _gate.Release(); }
    }

    private async Task<int> AssignToExistingCoreAsync(List<FaceEntity> list)
    {
        var protos = await LoadPrototypesAsync();
        if (protos.Count == 0) return 0;
        var links = new List<PersonFaceEntity>();
        foreach (var f in list)
        {
            if (f.Embedding == null || f.EmbeddingModelVersion != embedder.ModelVersion) continue;
            var m = matcher.FindBestMatch(VectorMath.FromBytes(f.Embedding), protos, f.Id);
            if (m is not { Confidence: MatchConfidence.Strong }) continue;   // ambiguous/weak → stays Unknown
            links.Add(NewLink(m.PersonId, f.Id, m.Score, FaceAssignmentState.AutomaticMatch));
        }
        await persons.SaveLinksAsync(links);
        foreach (var id in links.Select(l => l.PersonId).Distinct()) await RefreshRepresentativeAsync(id);
        if (links.Count > 0) PeopleChanged?.Invoke();
        return links.Count;
    }

    /// <summary>Incremental clustering of everything unassigned; returns number of new people.</summary>
    public async Task<int> ClusterUnassignedAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var unassigned = await faces.GetUnassignedWithEmbeddingAsync(embedder.ModelVersion, options.MinQuality);
            if (unassigned.Count == 0) return 0;

            // First try existing people so a new photo of Peter doesn't spawn "Person 9".
            await AssignToExistingCoreAsync(unassigned);
            unassigned = await faces.GetUnassignedWithEmbeddingAsync(embedder.ModelVersion, options.MinQuality);
            if (unassigned.Count < Math.Max(1, options.ClusterMinPoints)) return 0;

            var vecs = unassigned.Select(f => VectorMath.FromBytes(f.Embedding!)).ToList();
            var clusters = await Task.Run(() => clusterer.Cluster(vecs), ct);

            var created = 0;
            foreach (var cluster in clusters)
            {
                var now = DateTime.UtcNow;
                var person = new PersonEntity { Id = Guid.NewGuid(), CreatedAt = now, UpdatedAt = now };
                await persons.UpsertAsync(person);
                var members = cluster.Select(i => unassigned[i]).ToList();
                // Representativeness: similarity to cluster centroid.
                var centroid = Centroid(members.Select(m => VectorMath.FromBytes(m.Embedding!)));
                await persons.SaveLinksAsync(members.Select(m =>
                    NewLink(person.Id, m.Id, VectorMath.Dot(centroid, VectorMath.FromBytes(m.Embedding!)), FaceAssignmentState.AutomaticMatch)));
                await RefreshRepresentativeAsync(person.Id);
                created++;
            }
            if (created > 0) PeopleChanged?.Invoke();
            return created;
        }
        finally { _gate.Release(); }
    }

    private static float[] Centroid(IEnumerable<float[]> vs)
    {
        float[]? sum = null; var n = 0;
        foreach (var v in vs) { sum ??= new float[v.Length]; for (var i = 0; i < v.Length; i++) sum[i] += v[i]; n++; }
        sum ??= [];
        VectorMath.Normalize(sum);
        return sum;
    }

    private static PersonFaceEntity NewLink(Guid personId, Guid faceId, float conf, FaceAssignmentState state) => new()
    {
        Key = PersonFaceEntity.MakeKey(personId, faceId), PersonId = personId, FaceId = faceId, Confidence = conf,
        State = (int)state, IsConfirmed = state == FaceAssignmentState.UserConfirmed
    };

    // ---- representative face ------------------------------------------------------------------

    public async Task RefreshRepresentativeAsync(Guid personId)
    {
        var p = await persons.GetAsync(personId);
        if (p == null) return;
        var fs = await faces.GetForPersonAsync(personId);
        var links = (await persons.GetLinksAsync(personId)).ToDictionary(l => l.FaceId);
        if (p.PrimaryFaceId is { } pin && fs.Any(f => f.Id == pin) && links.TryGetValue(pin, out var pl) && pl.State != (int)FaceAssignmentState.UserRejected)
        {
            p.RepresentativeFaceId = pin; p.UpdatedAt = DateTime.UtcNow; await persons.UpsertAsync(p); return;
        }
        p.PrimaryFaceId = null;   // the chosen face moved away or was removed
        var best = fs.OrderByDescending(f => links.TryGetValue(f.Id, out var l) && l.IsConfirmed ? 1 : 0)
                     .ThenByDescending(f => f.QualityScore).FirstOrDefault();
        p.RepresentativeFaceId = best?.Id;
        p.UpdatedAt = DateTime.UtcNow;
        await persons.UpsertAsync(p);
    }

    // ---- user corrections -------------------------------------------------------------------

    /// <summary>Choose which of the person's faces is their main picture (people list, naming, suggestions).</summary>
    public async Task SetPrimaryFaceAsync(Guid personId, Guid faceId)
    {
        var p = await persons.GetAsync(personId) ?? throw new InvalidOperationException("Person not found.");
        if (await persons.GetLinkAsync(personId, faceId) == null) throw new InvalidOperationException("That face isn't linked to this person.");
        p.PrimaryFaceId = faceId;
        await persons.UpsertAsync(p);
        await RefreshRepresentativeAsync(personId);
        PeopleChanged?.Invoke();
    }

    public async Task RenameAsync(Guid personId, string? name)
    {
        var p = await persons.GetAsync(personId) ?? throw new InvalidOperationException("Person not found.");
        name = name?.Trim();
        p.DisplayName = string.IsNullOrEmpty(name) ? null : name;
        p.IsNamed = p.DisplayName != null;
        p.UpdatedAt = DateTime.UtcNow;
        await persons.UpsertAsync(p);
        PeopleChanged?.Invoke();
    }

    /// <summary>Merge sources into target. Rejections on the target win over merged-in faces.</summary>
    public async Task MergeAsync(Guid targetId, IEnumerable<Guid> sourceIds)
    {
        await _gate.WaitAsync();
        try
        {
            var target = await persons.GetAsync(targetId) ?? throw new InvalidOperationException("Target not found.");
            var rejected = await persons.GetRejectedFaceIdsAsync(targetId);
            foreach (var sid in sourceIds.Where(s => s != targetId))
            {
                var src = await persons.GetAsync(sid);
                if (src == null) continue;
                var links = await persons.GetLinksAsync(sid);
                var moved = new List<PersonFaceEntity>();
                foreach (var l in links)
                {
                    if (rejected.Contains(l.FaceId) && l.State != (int)FaceAssignmentState.UserRejected) continue;
                    var existing = await persons.GetLinkAsync(targetId, l.FaceId);
                    if (existing != null && existing.IsConfirmed) continue;
                    moved.Add(new PersonFaceEntity
                    {
                        Key = PersonFaceEntity.MakeKey(targetId, l.FaceId), PersonId = targetId, FaceId = l.FaceId,
                        Confidence = l.Confidence, IsConfirmed = l.IsConfirmed, State = l.State
                    });
                }
                await persons.SaveLinksAsync(moved);
                if (!target.IsNamed && src.IsNamed) { target.DisplayName = src.DisplayName; target.IsNamed = true; }
                await persons.DeleteAsync(sid);
            }
            await persons.UpsertAsync(target);
            await RefreshRepresentativeAsync(targetId);
        }
        finally { _gate.Release(); }
        PeopleChanged?.Invoke();
    }

    /// <summary>"Not this person": persists a rejection so clustering never puts the face back.</summary>
    public async Task RejectFaceAsync(Guid personId, Guid faceId)
    {
        await persons.SaveLinkAsync(new PersonFaceEntity
        {
            Key = PersonFaceEntity.MakeKey(personId, faceId), PersonId = personId, FaceId = faceId,
            Confidence = 0, IsConfirmed = false, State = (int)FaceAssignmentState.UserRejected
        });
        await RefreshRepresentativeAsync(personId);
        PeopleChanged?.Invoke();
    }

    public async Task ConfirmFaceAsync(Guid personId, Guid faceId)
    {
        var l = await persons.GetLinkAsync(personId, faceId);
        if (l == null) return;
        l.IsConfirmed = true; l.State = (int)FaceAssignmentState.UserConfirmed;
        await persons.SaveLinkAsync(l);
        await RefreshRepresentativeAsync(personId);
        PeopleChanged?.Invoke();
    }

    public async Task DeletePersonAsync(Guid personId)
    {
        await persons.DeleteAsync(personId);
        PeopleChanged?.Invoke();
    }

    /// <summary>Faces in the person that are the least similar to the rest — candidates for "Is this Peter?".</summary>
    public async Task<List<FaceEntity>> GetFacesToReviewAsync(Guid personId, int max = 12)
    {
        var links = (await persons.GetLinksAsync(personId)).ToDictionary(l => l.FaceId);
        var fs = (await faces.GetForPersonAsync(personId)).Where(f => f.Embedding != null && !(links.TryGetValue(f.Id, out var l) && l.IsConfirmed)).ToList();
        if (fs.Count == 0) return fs;
        var vecs = fs.Select(f => VectorMath.FromBytes(f.Embedding!)).ToList();
        var all = (await faces.GetForPersonAsync(personId)).Where(f => f.Embedding != null).Select(f => VectorMath.FromBytes(f.Embedding!));
        var c = Centroid(all);
        return fs.Select((f, i) => (f, s: VectorMath.Dot(c, vecs[i]))).OrderBy(x => x.s).Take(max).Select(x => x.f).ToList();
    }
}
