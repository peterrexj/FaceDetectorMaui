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
