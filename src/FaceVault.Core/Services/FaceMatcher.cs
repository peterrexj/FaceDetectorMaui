using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

/// <summary>Max cosine similarity against each person's prototypes; thresholds come from options.</summary>
public sealed class FaceMatcher(RecognitionOptions options) : IFaceMatcher
{
    public FaceMatch? FindBestMatch(float[] embedding, IReadOnlyList<PersonPrototypes> people, Guid? faceId = null)
    {
        FaceMatch? best = null;
        foreach (var person in people)
        {
            if (faceId is { } id && person.RejectedFaceIds.Contains(id)) continue;
            float score = float.MinValue;
            foreach (var p in person.Embeddings)
                if (p.Length == embedding.Length) score = Math.Max(score, VectorMath.Dot(embedding, p));
            if (score == float.MinValue) continue;
            if (best == null || score > best.Score)
                best = new FaceMatch(person.PersonId, score, Classify(score));
        }
        return best is { Confidence: not MatchConfidence.None } ? best : null;
    }

    public MatchConfidence Classify(float score) =>
        score >= options.StrongMatchThreshold ? MatchConfidence.Strong
        : score >= options.PossibleMatchThreshold ? MatchConfidence.Possible
        : MatchConfidence.None;
}
