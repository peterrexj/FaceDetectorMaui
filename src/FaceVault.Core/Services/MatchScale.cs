namespace FaceVault.Core.Services;

/// <summary>
/// Turns a raw cosine similarity into a 0-100 "how sure" figure for display. The raw scale is awkward for people:
/// the same person usually scores only 0.5-0.7, so "55%" would look like a coin-flip. This maps the model's own thresholds
/// (0.42 = possible, 0.55 = strong) onto 50 and 80. It is a display scale, NOT a probability.
/// </summary>
public static class MatchScale
{
    private static (float Cos, float Pct)[] Points = [(0.20f, 0), (0.42f, 50), (0.55f, 80), (0.75f, 100)];

    /// <summary>Cosine at or above which a match is shown as "very close" / "close". Follow the active model (<see cref="Configure"/>).</summary>
    public static float StrongCosine { get; private set; } = 0.55f;
    public static float CloseCosine { get; private set; } = 0.48f;

    /// <summary>Re-anchors the display scale on a model's own thresholds. For w600k_mbf (0.42 / 0.55) this is exactly the original scale.</summary>
    public static void Configure(Models.EmbeddingModelSpec spec)
    {
        var possible = spec.PossibleMatch; var strong = spec.StrongMatch;
        Points = [(Math.Max(0.05f, possible - 0.22f), 0), (possible, 50), (strong, 80), (strong + 0.20f, 100)];
        StrongCosine = strong; CloseCosine = strong - 0.07f;
    }

    public static int ToPercent(float cosine)
    {
        if (cosine <= Points[0].Cos) return 0;
        for (var i = 1; i < Points.Length; i++)
        {
            if (cosine > Points[i].Cos) continue;
            var (c0, p0) = Points[i - 1]; var (c1, p1) = Points[i];
            return (int)Math.Round(p0 + (cosine - c0) / (c1 - c0) * (p1 - p0));
        }
        return 100;
    }

    /// <summary>Inverse of <see cref="ToPercent"/>: the raw cosine that displays as this percentage.</summary>
    public static float ToCosine(int percent)
    {
        if (percent <= Points[0].Pct) return Points[0].Cos;
        for (var i = 1; i < Points.Length; i++)
        {
            if (percent > Points[i].Pct) continue;
            var (c0, p0) = Points[i - 1]; var (c1, p1) = Points[i];
            return c0 + (percent - p0) / (p1 - p0) * (c1 - c0);
        }
        return Points[^1].Cos;
    }
}
