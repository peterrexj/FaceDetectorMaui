using FaceVault.Core.Data.Entities;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

/// <summary>A face that looks like a given person, wherever it currently sits: unassigned, in another group, or in their own group but not yet confirmed (FromPersonId == that person).</summary>
public sealed record PersonMatch(Guid FaceId, string PhotoId, float Score, Guid? FromPersonId, string? FromName)
{
    public int Percent => MatchScale.ToPercent(Score);
}

/// <summary>Everything needed to take a bulk accept back.</summary>
public sealed record AcceptReceipt(
    Guid PersonId, IReadOnlyList<Guid> FaceIds, IReadOnlyList<PersonFaceEntity> RemovedLinks,
    IReadOnlyList<PersonEntity> DeletedPersons, Guid? PreviousPrimaryFaceId);

/// <summary>Everything needed to take a bulk "not this person" back.</summary>
public sealed record RejectReceipt(Guid PersonId, IReadOnlyList<Guid> FaceIds, IReadOnlyList<PersonFaceEntity> PreviousLinks);

/// <summary>
/// The "person workspace" engine: finds every face that matches ONE person across all groups, and lets the user accept or
/// reject them in bulk. Accepting moves the faces into the person as confirmed; groups left empty (and unnamed) disappear.
/// </summary>
public sealed class PersonMatchService(
    FaceRepository faces, PersonRepository persons, PersonService personService, IFaceEmbedder embedder, RecognitionOptions options, FreeTierService? gate = null)
{
    /// <summary>Lowest match worth showing (the model's own "possible" level).</summary>
    public const int MinPercent = 50;
    /// <summary>Default line between "accept them all" and "check by hand".</summary>
    public const int StrongPercent = 80;

    /// <summary>All faces at or above <paramref name="minPercent"/> that could be this person, best first, at most one per photo.</summary>
    public async Task<IReadOnlyList<PersonMatch>> FindAsync(Guid personId, int minPercent = MinPercent, CancellationToken ct = default)
    {
        var mine = await faces.GetForPersonAsync(personId);
        var links = (await persons.GetLinksAsync(personId)).ToDictionary(l => l.FaceId);
        var rejected = links.Values.Where(l => l.State == (int)FaceAssignmentState.UserRejected).Select(l => l.FaceId).ToHashSet();
        var confirmedPhotos = mine.Where(f => links.TryGetValue(f.Id, out var l) && l.IsConfirmed).Select(f => f.PhotoId).ToHashSet();
        var protos = SelectPrototypes(mine.Where(f => f.Embedding != null && f.EmbeddingModelVersion == embedder.ModelVersion)
            .OrderByDescending(f => links.TryGetValue(f.Id, out var l) && l.IsConfirmed).ThenByDescending(f => f.QualityScore));
        if (protos.Count == 0) return [];

        var owners = (await persons.GetLiveFaceOwnersAsync()).GroupBy(o => o.FaceId).ToDictionary(g => g.Key, g => g.First());
        var all = await faces.GetAllWithEmbeddingAsync(embedder.ModelVersion);
        var floor = MatchScale.ToCosine(minPercent);

        return await Task.Run(() =>
        {
            var best = new Dictionary<string, PersonMatch>();   // one face per photo: a person appears once in a picture
            foreach (var f in all)
            {
                if (ct.IsCancellationRequested) break;
                if (f.QualityScore < options.MinQuality || rejected.Contains(f.Id) || confirmedPhotos.Contains(f.PhotoId)) continue;
                owners.TryGetValue(f.Id, out var owner);
                if (owner is { IsConfirmed: true } or { IsIgnored: true }) continue;   // already settled (theirs or someone else's); their own UNconfirmed faces ARE offered: that's the 'tick them all' case
                var e = VectorMath.FromBytes(f.Embedding!);
                var score = float.MinValue;
                // A person's own unconfirmed faces are valid prototypes AND valid candidates, so the same face can appear on
                // both sides. Comparing it against itself would always score a meaningless 100%, so that one prototype is skipped.
                foreach (var p in protos) if (p.FaceId != f.Id && p.Embedding.Length == e.Length) score = Math.Max(score, VectorMath.Dot(e, p.Embedding));
                if (score < floor) continue;
                if (!best.TryGetValue(f.PhotoId, out var cur) || score > cur.Score)
                    best[f.PhotoId] = new PersonMatch(f.Id, f.PhotoId, score, owner?.PersonId, owner?.Name);
            }
            return (IReadOnlyList<PersonMatch>)best.Values.OrderByDescending(m => m.Score).ToList();
        }, ct);
    }

    private List<(Guid FaceId, float[] Embedding)> SelectPrototypes(IEnumerable<FaceEntity> ordered)
    {
        var chosen = new List<(Guid FaceId, float[] Embedding)>();
        var max = options.MaxPrototypesPerPerson * 2;   // a wider spread than live assignment: this is a deliberate search
        foreach (var f in ordered)
        {
            var e = VectorMath.FromBytes(f.Embedding!);
            if (chosen.Count < 2 || chosen.All(c => VectorMath.Dot(c.Embedding, e) < options.PrototypeDiversity)) chosen.Add((f.Id, e));
            if (chosen.Count >= max) break;
        }
        return chosen;
    }

    /// <summary>Move the given faces into the person as confirmed, in one step. Returns a receipt for <see cref="UndoAsync"/>.</summary>
    public async Task<AcceptReceipt> AcceptAsync(Guid personId, IReadOnlyCollection<PersonMatch> matches)
    {
        if (gate != null) await gate.RequirePersonAsync(personId, "Adding matches");
        var person = await persons.GetAsync(personId) ?? throw new InvalidOperationException("Person not found.");
        var removed = new List<PersonFaceEntity>();
        var added = new List<PersonFaceEntity>();
        var accepted = new List<Guid>();
        var sources = new HashSet<Guid>();
        foreach (var m in matches)
        {
            var current = await persons.GetActiveLinkForFaceAsync(m.FaceId);
            if (current is { IsConfirmed: true } && current.PersonId != personId) continue;   // settled as someone else since the search
            if (current != null) { removed.Add(current); if (current.PersonId != personId) sources.Add(current.PersonId); }   // remembered so undo restores it
            added.Add(new PersonFaceEntity
            {
                Key = PersonFaceEntity.MakeKey(personId, m.FaceId), PersonId = personId, FaceId = m.FaceId, Confidence = m.Score,
                IsConfirmed = true, State = (int)FaceAssignmentState.UserConfirmed
            });
            accepted.Add(m.FaceId);
        }
        await persons.ApplyLinkChangesAsync(removed, added);

        // Groups the faces came from that are now empty and were never named: gone. Named ones are kept (a name is user data).
        var deleted = new List<PersonEntity>();
        foreach (var sid in sources)
        {
            var src = await persons.GetAsync(sid);
            if (src == null || src.IsNamed) { if (src != null) await personService.RefreshRepresentativeAsync(sid); continue; }
            var left = await persons.GetLinksAsync(sid);
            if (left.Any(l => l.State != (int)FaceAssignmentState.UserRejected)) { await personService.RefreshRepresentativeAsync(sid); continue; }
            removed.AddRange(left);   // rejection rows go with the group; keep them for undo
            deleted.Add(src);
            await persons.DeleteAsync(sid);
        }
        await personService.RefreshRepresentativeAsync(personId);
        await personService.NotifyChangedAsync();
        return new AcceptReceipt(personId, accepted, removed, deleted, person.PrimaryFaceId);
    }

    /// <summary>"Not this person" for many faces at once; remembered so they are never offered again.</summary>
    public async Task<RejectReceipt> RejectAsync(Guid personId, IEnumerable<Guid> faceIds)
    {
        var ids = faceIds.ToList();
        var previous = new List<PersonFaceEntity>();   // a face in their own group has a link that the rejection replaces
        foreach (var id in ids) if (await persons.GetLinkAsync(personId, id) is { } l) previous.Add(l);
        var rows = ids.Select(id => new PersonFaceEntity
        {
            Key = PersonFaceEntity.MakeKey(personId, id), PersonId = personId, FaceId = id, Confidence = 0,
            IsConfirmed = false, State = (int)FaceAssignmentState.UserRejected
        }).ToList();
        await persons.SaveLinksAsync(rows);
        await personService.RefreshRepresentativeAsync(personId);
        await personService.NotifyChangedAsync();
        return new RejectReceipt(personId, ids, previous);
    }

    /// <summary>Take a bulk "not this person" back exactly as it was.</summary>
    public async Task UndoRejectAsync(RejectReceipt r)
    {
        var rejections = r.FaceIds.Select(id => new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(r.PersonId, id) });
        await persons.ApplyLinkChangesAsync(rejections, r.PreviousLinks);
        await personService.RefreshRepresentativeAsync(r.PersonId);
        await personService.NotifyChangedAsync();
    }

    /// <summary>Faces previously marked "not this person", so a wrong click can be put right at any time.</summary>
    public Task<List<FaceEntity>> GetRejectedAsync(Guid personId) => faces.GetRejectedForPersonAsync(personId);

    /// <summary>Forget the rejection: the faces go back to being candidates (or unassigned).</summary>
    public async Task RestoreRejectedAsync(Guid personId, IEnumerable<Guid> faceIds)
    {
        var rejections = faceIds.Select(id => new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(personId, id) });
        await persons.ApplyLinkChangesAsync(rejections, []);
        await personService.NotifyChangedAsync();
    }

    /// <summary>Add faces the user picked by hand (the matcher missed them, e.g. an upside-down photo). Confirmed straight away.</summary>
    public Task<AcceptReceipt> AddByHandAsync(Guid personId, IEnumerable<(Guid FaceId, string PhotoId)> picked)
        => AcceptAsync(personId, picked.Select(p => new PersonMatch(p.FaceId, p.PhotoId, 1f, null, null)).ToList());

    /// <summary>Put everything back exactly as it was before <see cref="AcceptAsync"/>.</summary>
    public async Task UndoAsync(AcceptReceipt r)
    {
        var added = r.FaceIds.Select(id => new PersonFaceEntity { Key = PersonFaceEntity.MakeKey(r.PersonId, id) });
        foreach (var p in r.DeletedPersons) await persons.UpsertAsync(p);
        await persons.ApplyLinkChangesAsync(added, r.RemovedLinks);
        foreach (var id in r.RemovedLinks.Select(l => l.PersonId).Distinct().Append(r.PersonId)) await personService.RefreshRepresentativeAsync(id);
        await personService.NotifyChangedAsync();
    }
}
