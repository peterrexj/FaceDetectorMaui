using FaceVault.Core.Services;

namespace FaceVault.App.Services;

/// <summary>Persisted "how big should face/people tiles be" preference, read by every <see cref="Controls.AdaptiveGridBehavior"/>.</summary>
public static class TileSizeService
{
    private const string Key = "tile_size_index";

    public static event Action? Changed;

    public static TileSize Current
    {
        get => (TileSize)Preferences.Default.Get(Key, (int)TileSize.Medium);
        set
        {
            if (value == Current) return;
            Preferences.Default.Set(Key, (int)value);
            Changed?.Invoke();
        }
    }
}

/// <summary>
/// Sizes that follow the tile-size setting, for XAML to bind to
/// (<c>{Binding Source={x:Static svc:TileMetrics.Instance}, Path=FaceRing}</c>). Updates live when the setting changes.
/// </summary>
public sealed class TileMetrics : System.ComponentModel.INotifyPropertyChanged
{
    public static TileMetrics Instance { get; } = new();
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    private TileMetrics() => TileSizeService.Changed += () =>
        MainThread.BeginInvokeOnMainThread(() => PropertyChanged?.Invoke(this, new(string.Empty)));   // empty name = every property

    private static double S(double basis, double min, double max) => Math.Clamp(basis * TileSizeScale.Multiplier(TileSizeService.Current), min, max);

    /// <summary>The round face with its match percentage (Find &amp; confirm, Deep match).</summary>
    public double FaceRing => S(96, 64, 190);
    /// <summary>Width of that face's column (ring + name).</summary>
    public double FaceTileWidth => S(108, 72, 210);
    /// <summary>Height of a face tile in "Not grouped yet".</summary>
    public double FaceBoxHeight => S(78, 56, 170);
    /// <summary>Height of a photo tile in the Photos grid.</summary>
    public double PhotoTileHeight => S(130, 96, 250);
    /// <summary>The face circle on a People card.</summary>
    public double PersonAvatar => S(104, 64, 200);
}
