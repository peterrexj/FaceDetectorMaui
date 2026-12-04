namespace FaceVault.Core.Services;

public enum TileSize { Small, Medium, Large, XLarge }

/// <summary>How much bigger/smaller face and people tiles should be drawn, relative to each page's base tile width.</summary>
public static class TileSizeScale
{
    public static readonly string[] Labels = ["Small", "Medium", "Large", "X-Large"];

    public static double Multiplier(TileSize size) => size switch
    {
        TileSize.Small => 0.78,
        TileSize.Medium => 1.0,
        TileSize.Large => 1.3,
        TileSize.XLarge => 1.65,
        _ => 1.0
    };
}

/// <summary>The grid-column math behind <c>AdaptiveGridBehavior</c>: how many columns fit a given width.</summary>
public static class AdaptiveGrid
{
    public static int ComputeSpan(double width, double gap, double minItemWidth, int minSpan, int maxSpan, double sizeMultiplier = 1.0)
    {
        var itemWidth = Math.Max(1, minItemWidth) * Math.Max(0.01, sizeMultiplier);
        var span = (int)Math.Floor((width + gap) / (itemWidth + gap));
        return Math.Clamp(span, Math.Max(1, minSpan), Math.Max(minSpan, maxSpan));
    }
}
