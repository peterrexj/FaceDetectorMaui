using FaceVault.Core.Data.Entities;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

public enum MergeStrength { Possible, Likely, VeryLikely }

/// <summary>Two people who probably are the same person. <see cref="Score"/> is the best cosine similarity between their face prototypes.</summary>
public sealed record MergeSuggestion(Guid AId, Guid BId, float Score)
{
    public MergeStrength Strength => Score >= 0.55f ? MergeStrength.VeryLikely : Score >= 0.48f ? MergeStrength.Likely : MergeStrength.Possible;
}

/// <summary>
/// Finds people who are probably the same person but ended up as separate entries (a different pose, lighting or age
/// puts them in two clusters). Suggestions only — nothing is merged without the user's say-so.
/// A pair is never suggested when
///  • they appear together in any photo (one person can't be in a photo twice),
///  • both already have different names (that's the user's decision, not ours), or
///  • the user previously said "different people".
/// </summary>
public sealed class MergeSuggestionService(
    PersonRepository persons, FaceRepository faces, SettingsRepository settings, IFaceEmbedder embedder, RecognitionOptions options)
{
    public const int MaxSuggestions = 40;

    /// <summary>Result of the most recent search, best match first.</summary>
    public IReadOnlyList<MergeSuggestion> Latest { get; private set; } = [];

    private sealed record Candidate(Guid Id, bool Named, string? Name, List<float[]> Prototypes, HashSet<string> Photos);

    public async Task<IReadOnlyList<MergeSuggestion>> FindAsync(IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default)
    {
        var people = await LoadAsync(ct);
        var found = new List<MergeSuggestion>();
        for (var i = 0; i < people.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var a = people[i];
            for (var j = i + 1; j < people.Count; j++)
            {
                var b = people[j];
                if (a.Named && b.Named) continue;                         // two named people: the user's call
                if (a.Prototypes.Count == 0 || b.Prototypes.Count == 0) continue;
                if (a.Photos.Overlaps(b.Photos)) continue;                // together in a photo → different people
                var score = Best(a.Prototypes, b.Prototypes);
                if (score < options.PossibleMatchThreshold) continue;
                if (await IsDismissedAsync(a.Id, b.Id)) continue;
                found.Add(new MergeSuggestion(a.Id, b.Id, score));
            }
            progress?.Report((i + 1, people.Count));
        }
        Latest = found.OrderByDescending(s => s.Score).Take(MaxSuggestions).ToList();
        return Latest;
    }

    /// <summary>The user said these are different people: never suggest the pair again.</summary>
    public async Task DismissAsync(Guid a, Guid b)
    {
        await settings.SetAsync(Key(a, b), "1");
        Latest = Latest.Where(s => !Same(s, a, b)).ToList();
    }

    private async Task<bool> IsDismissedAsync(Guid a, Guid b) => await settings.GetAsync(Key(a, b)) == "1";

    private static string Key(Guid a, Guid b)
        => string.CompareOrdinal(a.ToString(), b.ToString()) <= 0 ? $"NotSame:{a}:{b}" : $"NotSame:{b}:{a}";

    private static bool Same(MergeSuggestion s, Guid a, Guid b) => (s.AId == a && s.BId == b) || (s.AId == b && s.BId == a);

    private static float Best(List<float[]> a, List<float[]> b)
    {
        var best = -1f;
        foreach (var x in a) foreach (var y in b) { var d = VectorMath.Dot(x, y); if (d > best) best = d; }
        return best;
    }

    private async Task<List<Candidate>> LoadAsync(CancellationToken ct)
    {
        var all = (await persons.GetAllAsync()).Where(p => !p.IsIgnored).ToList();
        var linkSets = new Dictionary<Guid, List<PersonFaceEntity>>();
        foreach (var p in all)
        {
            ct.ThrowIfCancellationRequested();
            linkSets[p.Id] = (await persons.GetLinksAsync(p.Id)).Where(l => l.State != (int)FaceAssignmentState.UserRejected).ToList();
        }
        var byId = (await faces.GetByIdsAsync(linkSets.Values.SelectMany(v => v.Select(l => l.FaceId)).Distinct())).ToDictionary(f => f.Id);

        var result = new List<Candidate>();
        foreach (var p in all)
        {
            var mine = linkSets[p.Id].Where(l => byId.ContainsKey(l.FaceId)).ToList();
            if (mine.Count == 0) continue;
            var photoIds = new HashSet<string>();
            foreach (var l in mine) photoIds.Add(byId[l.FaceId].PhotoId);
            var ordered = mine.Select(l => (f: byId[l.FaceId], l))
                              .Where(x => x.f.Embedding != null && x.f.EmbeddingModelVersion == embedder.ModelVersion)
                              .OrderByDescending(x => x.l.IsConfirmed).ThenByDescending(x => x.f.QualityScore)
                              .Select(x => VectorMath.FromBytes(x.f.Embedding!)).ToList();
            result.Add(new Candidate(p.Id, p.IsNamed, p.DisplayName, Diverse(ordered), photoIds));
        }
        return result;
    }

    /// <summary>Greedy diverse selection (same idea as the matcher's prototypes).</summary>
    private List<float[]> Diverse(List<float[]> ordered)
    {
        var chosen = new List<float[]>();
        foreach (var e in ordered)
        {
            if (chosen.Count < 2 || chosen.All(c => VectorMath.Dot(c, e) < options.PrototypeDiversity)) chosen.Add(e);
            if (chosen.Count >= options.MaxPrototypesPerPerson) break;
        }
        return chosen;
    }
}
