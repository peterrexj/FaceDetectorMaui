using FaceVault.Core.Data;
using FaceVault.Core.Data.Entities;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

public sealed record RestoredSource(PersonEntity Person, List<PersonFaceEntity> Links);

/// <summary>Everything needed to reverse a merge: the target's prior state, the links it had before any were overwritten
/// by the merge, every face id the merge moved onto the target, and each merged-away person with their original links.</summary>
public sealed record MergeReceipt(
    PersonEntity TargetBefore,
    IReadOnlyList<PersonFaceEntity> OverwrittenTargetLinks,
    IReadOnlyList<Guid> MovedFaceIds,
    IReadOnlyList<RestoredSource> RestoredSources);

/// <summary>Everything needed to reverse a <see cref="PersonService.SplitFacesAsync"/>: the source person's prior state
/// (and whether it got deleted because it became empty), the original (source-keyed) links for the moved faces, which
/// target they went to, whether that target was newly created, and any of the target's own links they overwrote.</summary>
public sealed record SplitReceipt(
    PersonEntity SourceBefore,
    bool SourceWasDeleted,
    IReadOnlyList<PersonFaceEntity> MovedLinksOriginal,
    Guid TargetId,
    bool TargetWasCreated,
    IReadOnlyList<PersonFaceEntity> OverwrittenTargetLinks);

/// <summary>Matching, clustering and every user correction (name / merge / reject / confirm).</summary>
public sealed class PersonService(
    FaceRepository faces, PersonRepository persons, IFaceMatcher matcher, IFaceClusterer clusterer,
    IFaceEmbedder embedder, RecognitionOptions options, MergeHistoryRepository history, FreeTierService? gate = null)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>How long a removed person stays in the trash before being purged for good.</summary>
    public const int TrashRetentionDays = 30;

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
        finally { _protoCache = null; _gate.Release(); }
    }

    // ---- prototypes ------------------------------------------------------------------------

    private List<PersonPrototypes>? _protoCache;
    /// <summary>Drop cached prototypes (the scan calls this per batch so outside edits are picked up).</summary>
    public void InvalidatePrototypes() => _protoCache = null;
    private bool _cacheEnabled;
    /// <summary>Scan sessions opt in to caching prototypes across photos; everywhere else they're loaded fresh.</summary>
    public void UseScanCache(bool on) { _cacheEnabled = on; _protoCache = null; }

    private async Task<List<PersonPrototypes>> LoadPrototypesAsync()
    {
        if (_cacheEnabled && _protoCache != null) return _protoCache;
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
        if (_cacheEnabled) _protoCache = result;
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
    public async Task<int> AssignToExistingAsync(IEnumerable<FaceEntity> newFaces, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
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
        finally { _protoCache = null; _gate.Release(); }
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
        if (gate != null) await gate.RequirePersonAsync(personId, "Choosing a main photo");
        var p = await persons.GetAsync(personId) ?? throw new InvalidOperationException("Person not found.");
        if (await persons.GetLinkAsync(personId, faceId) == null) throw new InvalidOperationException("That face isn't linked to this person.");
        p.PrimaryFaceId = faceId;
        await persons.UpsertAsync(p);
        await RefreshRepresentativeAsync(personId);
        PeopleChanged?.Invoke();
    }

    public async Task RenameAsync(Guid personId, string? name)
    {
        if (gate != null) await gate.RequirePersonAsync(personId, "Renaming this person");
        var p = await persons.GetAsync(personId) ?? throw new InvalidOperationException("Person not found.");
        name = name?.Trim();
        p.DisplayName = string.IsNullOrEmpty(name) ? null : name;
        p.IsNamed = p.DisplayName != null;
        p.UpdatedAt = DateTime.UtcNow;
        await persons.UpsertAsync(p);
        PeopleChanged?.Invoke();
    }

    /// <summary>Merge sources into target. Rejections on the target win over merged-in faces. Returns a receipt for <see cref="UndoMergeAsync"/>.</summary>
    public async Task<MergeReceipt> MergeAsync(Guid targetId, IEnumerable<Guid> sourceIds)
    {
        if (gate != null)
        {
            await gate.RequirePersonAsync(targetId, "Merging people");
            foreach (var sid in sourceIds) await gate.RequirePersonAsync(sid, "Merging people");
        }
        MergeReceipt receipt;
        await _gate.WaitAsync();
        try
        {
            var target = await persons.GetAsync(targetId) ?? throw new InvalidOperationException("Target not found.");
            var targetBefore = Clone(target);
            var rejected = await persons.GetRejectedFaceIdsAsync(targetId);
            var restoredSources = new List<RestoredSource>();
            var overwrittenTargetLinks = new List<PersonFaceEntity>();
            var movedFaceIds = new List<Guid>();
            foreach (var sid in sourceIds.Where(s => s != targetId).Distinct())
            {
                var src = await persons.GetAsync(sid);
                if (src == null) continue;
                var links = await persons.GetLinksAsync(sid);
                restoredSources.Add(new RestoredSource(Clone(src), links.Select(Clone).ToList()));
                var moved = new List<PersonFaceEntity>();
                foreach (var l in links)
                {
                    if (rejected.Contains(l.FaceId) && l.State != (int)FaceAssignmentState.UserRejected) continue;
                    var existing = await persons.GetLinkAsync(targetId, l.FaceId);
                    if (existing != null && existing.IsConfirmed) continue;
                    if (existing != null) overwrittenTargetLinks.Add(Clone(existing));
                    moved.Add(new PersonFaceEntity
                    {
                        Key = PersonFaceEntity.MakeKey(targetId, l.FaceId), PersonId = targetId, FaceId = l.FaceId,
                        Confidence = l.Confidence, IsConfirmed = l.IsConfirmed, State = l.State
                    });
                    movedFaceIds.Add(l.FaceId);
                }
                await persons.SaveLinksAsync(moved);
                if (!target.IsNamed && src.IsNamed) { target.DisplayName = src.DisplayName; target.IsNamed = true; }
                await persons.DeleteAsync(sid);
            }
            await persons.UpsertAsync(target);
            await RefreshRepresentativeAsync(targetId);
            receipt = new MergeReceipt(targetBefore, overwrittenTargetLinks, movedFaceIds.Distinct().ToList(), restoredSources);
            if (restoredSources.Count > 0)
                await history.AddAsync(new MergeHistoryEntity
                {
                    Id = Guid.NewGuid(), MergedAt = DateTime.UtcNow, TargetId = targetId,
                    TargetName = target.DisplayName ?? "Unnamed person",
                    SourceNames = string.Join("; ", restoredSources.Select(s => s.Person.DisplayName ?? "Unnamed person")),
                    FaceCount = movedFaceIds.Distinct().Count()
                });
        }
        finally { _protoCache = null; _gate.Release(); }
        PeopleChanged?.Invoke();
        return receipt;
    }

    /// <summary>Reverses a <see cref="MergeAsync"/>: brings back every merged-away person exactly as they were, and undoes any
    /// links/name the target picked up from them.</summary>
    public async Task UndoMergeAsync(MergeReceipt receipt)
    {
        await _gate.WaitAsync();
        try
        {
            foreach (var faceId in receipt.MovedFaceIds) await persons.DeleteLinkAsync(receipt.TargetBefore.Id, faceId);
            await persons.SaveLinksAsync(receipt.OverwrittenTargetLinks);
            foreach (var s in receipt.RestoredSources)
            {
                await persons.UpsertAsync(s.Person);
                await persons.SaveLinksAsync(s.Links);
            }
            await persons.UpsertAsync(receipt.TargetBefore);
            await RefreshRepresentativeAsync(receipt.TargetBefore.Id);
            foreach (var s in receipt.RestoredSources) await RefreshRepresentativeAsync(s.Person.Id);
        }
        finally { _protoCache = null; _gate.Release(); }
        PeopleChanged?.Invoke();
    }

    /// <summary>Moves some of a person's faces to another person: a general "this was wrongly merged/grouped" fix,
    /// usable any time (not just right after a merge). Pass <paramref name="intoPersonId"/> to move into an existing
    /// person, or leave it null to split them off into a brand-new one (optionally named via <paramref name="newName"/>).
    /// Returns a receipt for <see cref="UndoSplitAsync"/>.</summary>
    public async Task<SplitReceipt> SplitFacesAsync(Guid sourceId, IEnumerable<Guid> faceIds, Guid? intoPersonId = null, string? newName = null)
    {
        SplitReceipt receipt;
        await _gate.WaitAsync();
        try
        {
            var source = await persons.GetAsync(sourceId) ?? throw new InvalidOperationException("Person not found.");
            var sourceBefore = Clone(source);
            var originalLinks = new List<PersonFaceEntity>();
            foreach (var fid in faceIds.Distinct())
            {
                var l = await persons.GetLinkAsync(sourceId, fid);
                if (l != null) originalLinks.Add(Clone(l));
            }

            Guid targetId; var targetCreated = intoPersonId == null;
            if (intoPersonId is { } existingId)
            {
                _ = await persons.GetAsync(existingId) ?? throw new InvalidOperationException("Target not found.");
                targetId = existingId;
            }
            else
            {
                var now = DateTime.UtcNow;
                var created = new PersonEntity { Id = Guid.NewGuid(), DisplayName = string.IsNullOrWhiteSpace(newName) ? null : newName.Trim(), CreatedAt = now, UpdatedAt = now };
                created.IsNamed = created.DisplayName != null;
                await persons.UpsertAsync(created);
                targetId = created.Id;
            }

            var overwrittenTargetLinks = new List<PersonFaceEntity>();
            var moved = new List<PersonFaceEntity>();
            foreach (var l in originalLinks)
            {
                var existingLink = await persons.GetLinkAsync(targetId, l.FaceId);
                if (existingLink is { IsConfirmed: true }) continue;       // target already confirmed this face: leave it
                if (existingLink != null) overwrittenTargetLinks.Add(Clone(existingLink));
                moved.Add(new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(targetId, l.FaceId), PersonId = targetId, FaceId = l.FaceId, Confidence = l.Confidence, IsConfirmed = l.IsConfirmed, State = l.State });
            }
            var movedOriginal = originalLinks.Where(l => moved.Any(m => m.FaceId == l.FaceId)).ToList();
            await persons.ApplyLinkChangesAsync(movedOriginal, moved);
            await RefreshRepresentativeAsync(targetId);

            var sourceDeleted = false;
            if (!source.IsNamed && (await persons.GetLinksAsync(sourceId)).Count == 0)
            {
                await persons.DeleteAsync(sourceId);
                sourceDeleted = true;
            }
            else await RefreshRepresentativeAsync(sourceId);

            receipt = new SplitReceipt(sourceBefore, sourceDeleted, movedOriginal, targetId, targetCreated, overwrittenTargetLinks);
        }
        finally { _protoCache = null; _gate.Release(); }
        PeopleChanged?.Invoke();
        return receipt;
    }

    /// <summary>Reverses a <see cref="SplitFacesAsync"/>: removes what it moved, restores the target's prior links (if any),
    /// deletes the target if it was created new, and brings the source back exactly as it was (recreating it if it had
    /// been emptied and deleted).</summary>
    public async Task UndoSplitAsync(SplitReceipt receipt)
    {
        await _gate.WaitAsync();
        try
        {
            if (receipt.TargetWasCreated)
            {
                await persons.DeleteAsync(receipt.TargetId);
            }
            else
            {
                foreach (var l in receipt.MovedLinksOriginal) await persons.DeleteLinkAsync(receipt.TargetId, l.FaceId);
                await persons.SaveLinksAsync(receipt.OverwrittenTargetLinks);
                await RefreshRepresentativeAsync(receipt.TargetId);
            }
            await persons.UpsertAsync(receipt.SourceBefore);
            await persons.SaveLinksAsync(receipt.MovedLinksOriginal);   // Key/PersonId already point back at the source
            await RefreshRepresentativeAsync(receipt.SourceBefore.Id);
        }
        finally { _protoCache = null; _gate.Release(); }
        PeopleChanged?.Invoke();
    }

    private static PersonEntity Clone(PersonEntity p) => new()
    {
        Id = p.Id, DisplayName = p.DisplayName, IsNamed = p.IsNamed, RepresentativeFaceId = p.RepresentativeFaceId,
        PrimaryFaceId = p.PrimaryFaceId, IsIgnored = p.IsIgnored, CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt
    };

    private static PersonFaceEntity Clone(PersonFaceEntity l) => new()
    {
        Key = l.Key, PersonId = l.PersonId, FaceId = l.FaceId, Confidence = l.Confidence, IsConfirmed = l.IsConfirmed, State = l.State
    };

    /// <summary>"Not this person": persists a rejection so clustering never puts the face back.</summary>
    public async Task RejectFaceAsync(Guid personId, Guid faceId)
    {
        if (gate != null) await gate.RequirePersonAsync(personId, "Editing this person");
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
        if (gate != null) await gate.RequirePersonAsync(personId, "Confirming faces");
        var l = await persons.GetLinkAsync(personId, faceId);
        if (l == null) return;
        l.IsConfirmed = true; l.State = (int)FaceAssignmentState.UserConfirmed;
        await persons.SaveLinkAsync(l);
        await RefreshRepresentativeAsync(personId);
        PeopleChanged?.Invoke();
    }

    /// <summary>Stop (or resume) tracking people. Their faces stay linked, so a new photo of them is quietly filed under them instead of showing up as a new unknown person.</summary>
    /// <summary>Star / unstar a person (favourites show on Home and sort first on People).</summary>
    public async Task SetFavoriteAsync(Guid personId, bool favorite)
    {
        var p = await persons.GetAsync(personId);
        if (p == null || p.IsFavorite == favorite) return;
        p.IsFavorite = favorite; p.UpdatedAt = DateTime.UtcNow;
        await persons.UpsertAsync(p);
        PeopleChanged?.Invoke();
    }

    public async Task SetIgnoredAsync(IEnumerable<Guid> personIds, bool ignored)
    {
        if (ignored) gate?.RequirePremium("Stop tracking");     // hiding people would shift who counts as "top 2"
        foreach (var id in personIds)
        {
            var p = await persons.GetAsync(id);
            if (p == null || p.IsIgnored == ignored) continue;
            p.IsIgnored = ignored; p.UpdatedAt = DateTime.UtcNow;
            await persons.UpsertAsync(p);
        }
        PeopleChanged?.Invoke();
    }

    /// <summary>"Remove this person": a reversible trash, not an immediate hard delete. Faces/links are left exactly
    /// as they are so a restore is perfect; the person is also treated as ignored meanwhile, so none of their faces
    /// are offered in matches, merge suggestions or quick-confirm while they're in the trash.</summary>
    public async Task DeletePersonAsync(Guid personId)
    {
        gate?.RequirePremium("Removing people");   // removing people would shift who counts as "top 2"
        var p = await persons.GetAsync(personId);
        if (p == null || p.DeletedAt != null) return;
        p.DeletedAt = DateTime.UtcNow; p.IsIgnored = true; p.UpdatedAt = DateTime.UtcNow;
        await persons.UpsertAsync(p);
        PeopleChanged?.Invoke();
    }

    /// <summary>Brings someone back from "Recently removed", exactly as they were (their faces were never touched).</summary>
    public async Task RestorePersonAsync(Guid personId)
    {
        var p = await persons.GetAsync(personId);
        if (p == null || p.DeletedAt == null) return;
        p.DeletedAt = null; p.IsIgnored = false; p.UpdatedAt = DateTime.UtcNow;
        await persons.UpsertAsync(p);
        PeopleChanged?.Invoke();
    }

    /// <summary>The real, unrecoverable delete — right away, instead of waiting out the trash retention period.</summary>
    public async Task DeleteForeverAsync(Guid personId)
    {
        await persons.DeleteAsync(personId);
        PeopleChanged?.Invoke();
    }

    /// <summary>Empties out anyone who has been in the trash longer than <see cref="TrashRetentionDays"/>. Safe to call often (e.g. on app start) — a no-op when there's nothing stale.</summary>
    public async Task<int> PurgeOldDeletedAsync()
    {
        var n = await persons.PurgeDeletedOlderThanAsync(DateTime.UtcNow.AddDays(-TrashRetentionDays));
        if (n > 0) PeopleChanged?.Invoke();
        return n;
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
