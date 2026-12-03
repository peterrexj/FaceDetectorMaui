namespace FaceVault.Core.Services;

/// <summary>
/// Turns a raw cosine similarity into a 0-100 "how sure" figure for display. The raw scale is awkward for people:
/// the same person usually scores only 0.5-0.7, so "55%" would look like a coin-flip. This maps the model's own thresholds
/// (0.42 = possible, 0.55 = strong) onto 50 and 80. It is a display scale, NOT a probability.
/// </summary>
public static class MatchScale
{
    private static readonly (float Cos, float Pct)[] Points = [(0.20f, 0), (0.42f, 50), (0.55f, 80), (0.75f, 100)];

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
