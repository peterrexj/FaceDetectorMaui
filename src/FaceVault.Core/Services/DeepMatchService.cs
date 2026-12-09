using FaceVault.Core.Data.Entities;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

public enum MatchStrength { Possible, Close, VeryClose }

/// <summary>One named person who might be the face in question. <see cref="Score"/> is cosine similarity (higher = closer).</summary>
public sealed record DeepCandidate(Guid PersonId, string Name, float Score, int FacesCompared, Guid? RepresentativeFaceId)
{
    public MatchStrength Strength => Score >= MatchScale.StrongCosine ? MatchStrength.VeryClose : Score >= MatchScale.CloseCosine ? MatchStrength.Close : MatchStrength.Possible;
    public int Percent => MatchScale.ToPercent(Score);
}

/// <summary>A face in some other photo that looks like the person being checked.</summary>
public sealed record LookalikeFace(Guid FaceId, string PhotoId, float Score)
{
    public int Percent => MatchScale.ToPercent(Score);
}

/// <summary>
/// A slower, more thorough "who is this?" for ONE face:
///  1. <see cref="WhoIsThisAsync"/> compares it with EVERY stored face of EVERY named person (even weak matches) and ranks the people.
///  2. <see cref="GetListFacesAsync"/> — "from your list": faces the app has already grouped with that person (or with this face) but nobody confirmed yet.
///  3. <see cref="ScanUnmarkedAsync"/> — on demand: searches every other face that carries no name yet for look-alikes.
/// A person already confirmed on another face in the same photo is left out (nobody appears twice in a photo), and so are
/// copies of the very same picture (the same photo imported twice) — those aren't "another photo of them".
/// Suggestions only: nothing is saved until the user confirms.
/// </summary>
public sealed class DeepMatchService(PersonRepository persons, FaceRepository faces, IFaceEmbedder embedder, RecognitionOptions options, FreeTierService? gate = null)
{
    public const int MaxCandidates = 5;
    public const int MaxListFaces = 60;
    public const int MaxScanResults = 80;
    private const int MaxReferences = 12;
    /// <summary>A person with thousands of photos: compare against their best 150 faces (confirmed first, then sharpest), not all of them.</summary>
    private const int MaxWhoReferences = 150;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FaceEntity, float[]> Decoded = new();
    /// <summary>The face's embedding as floats, decoded once per cached face instead of on every search.</summary>
    private static float[] Vec(FaceEntity f) => Decoded.GetValue(f, x => VectorMath.FromBytes(x.Embedding!));

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<FaceEntity>, Dictionary<Guid, FaceEntity>> Index = new();
    private async Task<Dictionary<Guid, FaceEntity>> IndexAsync()
        => Index.GetValue(await faces.GetAllWithEmbeddingAsync(embedder.ModelVersion), l => l.ToDictionary(f => f.Id));

    private async Task<FaceEntity?> UsableAsync(Guid faceId)
    {
        var f = await faces.GetAsync(faceId);
        return f?.Embedding != null && f.EmbeddingModelVersion == embedder.ModelVersion ? f : null;
    }

    // ---- who is this? ---------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<DeepCandidate>> WhoIsThisAsync(Guid faceId, CancellationToken ct = default)
    {
        var face = await UsableAsync(faceId);
        if (face == null) return [];

        var confirmedHere = new HashSet<Guid>();
        foreach (var other in await faces.GetForPhotoAsync(face.PhotoId))
        {
            if (other.Id == faceId) continue;
            var link = await persons.GetActiveLinkForFaceAsync(other.Id);
            if (link is { IsConfirmed: true }) confirmedHere.Add(link.PersonId);
        }

        var unlocked = gate == null ? null : await gate.UnlockedPeopleAsync();
        var named = (await persons.GetAllAsync()).Where(p => p.IsNamed && !p.IsIgnored && p.DisplayName != null && !confirmedHere.Contains(p.Id) && (unlocked == null || unlocked.Contains(p.Id))).ToList();
        var q = VectorMath.FromBytes(face.Embedding!);
        var floor = Math.Max(0.2f, options.PossibleMatchThreshold - 0.12f);
        var result = new List<DeepCandidate>();
        foreach (var p in named)
        {
            ct.ThrowIfCancellationRequested();
            var refs = await ReferencesAsync(p.Id, face.PhotoId, limit: MaxWhoReferences);
            if (refs.Count == 0) continue;
            var score = Combine(refs.Select(e => VectorMath.Dot(q, e)).OrderByDescending(x => x).ToList());
            if (score >= floor) result.Add(new DeepCandidate(p.Id, p.DisplayName!, score, refs.Count, p.RepresentativeFaceId));
        }
        return result.OrderByDescending(c => c.Score).Take(MaxCandidates).ToList();
    }

    // ---- from your list ---------------------------------------------------------------------------------------

    /// <summary>
    /// Faces in other photos that are already grouped with this face's own person and/or with <paramref name="personId"/>,
    /// but not confirmed. No threshold: the app has already put them there; the user just has to say yes or no.
    /// </summary>
    public async Task<IReadOnlyList<LookalikeFace>> GetListFacesAsync(Guid faceId, Guid? personId, CancellationToken ct = default)
    {
        var face = await UsableAsync(faceId);
        if (face == null) return [];
        var all = await faces.GetAllWithEmbeddingAsync(embedder.ModelVersion);
        var skipPhotos = SamePhotoSet(face, all);
        var confirmed = await persons.GetConfirmedFaceIdsAsync();

        var people = new HashSet<Guid>();
        if (personId is { } sel) people.Add(sel);
        if ((await persons.GetActiveLinkForFaceAsync(faceId))?.PersonId is { } own) people.Add(own);

        var refs = await BuildReferencesAsync(face, personId);
        var byId = all.ToDictionary(f => f.Id);
        var result = new Dictionary<Guid, LookalikeFace>();
        foreach (var pid in people)
        {
            var rejected = await persons.GetRejectedFaceIdsAsync(pid);
            foreach (var l in await persons.GetLinksAsync(pid))
            {
                ct.ThrowIfCancellationRequested();
                if (l.State == (int)FaceAssignmentState.UserRejected || l.IsConfirmed) continue;
                if (l.FaceId == faceId || confirmed.Contains(l.FaceId) || rejected.Contains(l.FaceId) || result.ContainsKey(l.FaceId)) continue;
                if (!byId.TryGetValue(l.FaceId, out var f) || skipPhotos.Contains(f.PhotoId)) continue;
                result[f.Id] = new LookalikeFace(f.Id, f.PhotoId, ScoreAgainst(refs, f));
            }
        }
        return result.Values.OrderByDescending(m => m.Score).Take(MaxListFaces).ToList();
    }

    // ---- scan the unmarked faces ----------------------------------------------------------------------------

    /// <summary>
    /// Searches every face that has no name yet (not confirmed, not linked to a named person) for look-alikes of this face
    /// and of <paramref name="personId"/>'s known faces. <paramref name="alreadyShown"/> are skipped (they're in "from your list").
    /// </summary>
    public Task<IReadOnlyList<LookalikeFace>> ScanUnmarkedAsync(Guid faceId, Guid? personId, IReadOnlySet<Guid>? alreadyShown = null,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default)
        => Task.Run<IReadOnlyList<LookalikeFace>>(async () =>
        {
            var face = await UsableAsync(faceId);
            if (face == null) return [];
            var all = await faces.GetAllWithEmbeddingAsync(embedder.ModelVersion);
            var skipPhotos = SamePhotoSet(face, all);
            var confirmed = await persons.GetConfirmedFaceIdsAsync();
            var named = await persons.GetFaceIdsLinkedToNamedAsync();
            var rejected = personId is { } pid ? await persons.GetRejectedFaceIdsAsync(pid) : [];
            var refs = await BuildReferencesAsync(face, personId);

            var found = new List<LookalikeFace>();
            for (var i = 0; i < all.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var f = all[i];
                if (f.Id != faceId && !skipPhotos.Contains(f.PhotoId) && !confirmed.Contains(f.Id) && !rejected.Contains(f.Id)
                    && !named.Contains(f.Id) && alreadyShown?.Contains(f.Id) != true)
                {
                    var score = ScoreAgainst(refs, f);
                    if (score >= options.PossibleMatchThreshold) found.Add(new LookalikeFace(f.Id, f.PhotoId, score));
                }
                if (i % 200 == 0) { progress?.Report((i + 1, all.Count)); await Task.Yield(); }
            }
            progress?.Report((all.Count, all.Count));
            return found.OrderByDescending(m => m.Score).Take(MaxScanResults).ToList();
        }, ct);

    /// <summary>How many more faces plausibly belong to this person (list + scan, "possible" or better) — drives the "N more look like X" prompts.</summary>
    public async Task<int> CountMoreAsync(Guid faceId, Guid personId, CancellationToken ct = default)
    {
        var list = await GetListFacesAsync(faceId, personId, ct);
        var scan = await ScanUnmarkedAsync(faceId, personId, list.Select(l => l.FaceId).ToHashSet(), null, ct);
        return list.Count(l => l.Percent >= 50) + scan.Count;
    }

    // ---- helpers ----------------------------------------------------------------------------------------------

    /// <summary>The face's own photo plus any copy of the same picture (same photo imported twice): none of their faces are "another photo of them".</summary>
    private static HashSet<string> SamePhotoSet(FaceEntity face, IReadOnlyList<FaceEntity> all)
    {
        var set = new HashSet<string> { face.PhotoId };
        var mine = all.Where(f => f.PhotoId == face.PhotoId).ToList();
        foreach (var other in all)
        {
            if (set.Contains(other.PhotoId)) continue;
            if (mine.Any(m => IsSamePicture(m, other))) set.Add(other.PhotoId);
        }
        return set;
    }

    /// <summary>
    /// Two faces in different photos with (nearly) the same box and the same-looking face are one picture seen twice.
    /// Genuine photos of one person never line up that precisely (on a real library: duplicates differ by ~0.000, real photos by &gt;0.05).
    /// </summary>
    public static bool IsSamePicture(FaceEntity a, FaceEntity b)
    {
        if (a.PhotoId == b.PhotoId || a.Embedding == null || b.Embedding == null) return false;
        var dx = Math.Abs(a.X + a.Width / 2 - b.X - b.Width / 2);
        var dy = Math.Abs(a.Y + a.Height / 2 - b.Y - b.Height / 2);
        if (dx > 0.01f || dy > 0.01f || b.Width <= 0 || Math.Abs(a.Width / b.Width - 1) > 0.06f) return false;
        return VectorMath.Dot(VectorMath.FromBytes(a.Embedding), VectorMath.FromBytes(b.Embedding)) >= 0.6f;
    }

    private async Task<List<float[]>> BuildReferencesAsync(FaceEntity face, Guid? personId)
    {
        var refs = new List<float[]> { VectorMath.FromBytes(face.Embedding!) };
        if (personId is { } pid) refs.AddRange(await ReferencesAsync(pid, face.PhotoId, MaxReferences));
        return refs;
    }

    private static float ScoreAgainst(List<float[]> refs, FaceEntity f)
    {
        var e = Vec(f);
        // best three dot products, without allocating per face (this runs for every face in the library)
        float b1 = float.MinValue, b2 = float.MinValue, b3 = float.MinValue;
        foreach (var r in refs)
        {
            var d = VectorMath.Dot(r, e);
            if (d > b1) { b3 = b2; b2 = b1; b1 = d; } else if (d > b2) { b3 = b2; b2 = d; } else if (d > b3) b3 = d;
        }
        var n = refs.Count >= 3 ? 3 : refs.Count;
        var top = n == 1 ? b1 : n == 2 ? (b1 + b2) / 2 : (b1 + b2 + b3) / 3;
        return 0.6f * b1 + 0.4f * top;
    }

    /// <summary>A person's stored face embeddings (current model, not rejected), skipping one photo; thinned to diverse ones when limited.</summary>
    private async Task<List<float[]>> ReferencesAsync(Guid personId, string excludePhotoId, int limit)
    {
        var links = (await persons.GetLinksAsync(personId)).Where(l => l.State != (int)FaceAssignmentState.UserRejected).ToList();
        var byId = await IndexAsync();   // cached faces: no per-call database read or vector decoding
        var ordered = links.Where(l => byId.ContainsKey(l.FaceId)).Select(l => (f: byId[l.FaceId], l))
            .Where(x => x.f.PhotoId != excludePhotoId && x.f.Embedding != null && x.f.EmbeddingModelVersion == embedder.ModelVersion)
            .OrderByDescending(x => x.l.IsConfirmed).ThenByDescending(x => x.f.QualityScore)
            .Select(x => Vec(x.f)).ToList();
        if (ordered.Count <= limit) return ordered;
        if (limit >= 100) return ordered.Take(limit).ToList();   // already best-first; thinning for diversity would cost more than it saves
        var chosen = new List<float[]>();
        foreach (var e in ordered)
        {
            if (chosen.Count < 2 || chosen.All(c => VectorMath.Dot(c, e) < options.PrototypeDiversity)) chosen.Add(e);
            if (chosen.Count >= limit) break;
        }
        return chosen;
    }

    /// <summary>Best single match, steadied by the three best (one lucky look-alike photo shouldn't win outright).</summary>
    public static float Combine(IReadOnlyList<float> sortedDescending)
    {
        var top = sortedDescending.Take(3).ToList();
        return 0.6f * top[0] + 0.4f * top.Average();
    }
}
