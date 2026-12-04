using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.Services;
using FaceVault.Core.Data;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ThemeService _theme;
    private readonly SettingsRepository _settings;
    private readonly FaceDatabase _db;
    private readonly IPhotoThumbnailStore _thumbs;
    private readonly PhotoRepository _photos;
    private readonly FaceRepository _faces;
    private readonly PersonRepository _persons;
    private readonly RecognitionOptions _options;
    private readonly Core.Services.ScanCoordinator? _scanner;
    private readonly IFaceEmbedder _embedder;
    private bool _loading;

    public SettingsViewModel(ThemeService theme, SettingsRepository settings, FaceDatabase db, IPhotoThumbnailStore thumbs,
        PhotoRepository photos, FaceRepository faces, PersonRepository persons, RecognitionOptions options,
        Core.Services.ScanCoordinator scanner, IFaceEmbedder embedder)
    {
        _theme = theme; _settings = settings; _db = db; _thumbs = thumbs; _photos = photos; _faces = faces;
        _persons = persons; _options = options; _scanner = scanner; _embedder = embedder;
    }

    public string[] Themes { get; } = ["Dark", "Light"];
    public string[] Modes { get; } = ["Balanced", "Fast", "Saver"];
    public string[] TileSizes { get; } = TileSizeScale.Labels;

    [ObservableProperty] private int themeIndex;
    [ObservableProperty] private int modeIndex;
    [ObservableProperty] private int tileSizeIndex;
    [ObservableProperty] private double strongThreshold;
    [ObservableProperty] private double clusterThreshold;
    [ObservableProperty] private string stats = "";
    [ObservableProperty] private string photoTotal = "0";
    [ObservableProperty] private string faceTotal = "0";
    [ObservableProperty] private string peopleTotal = "0";
    [ObservableProperty] private string modelStatus = "";
    [ObservableProperty] private string dbSize = "…";
    [ObservableProperty] private string faceThumbSize = "…";
    [ObservableProperty] private string photoThumbSize = "…";
    [ObservableProperty] private string pickedSize = "…";
    [ObservableProperty] private string totalSize = "…";
    [ObservableProperty] private bool hasPicked;
    [ObservableProperty] private string version = AppInfo.Current.VersionString;

    public async Task LoadAsync()
    {
        _loading = true;
        ThemeIndex = _theme.Current == ThemeChoice.Dark ? 0 : 1;
        ModeIndex = Enum.TryParse<ScanMode>(await _settings.GetAsync(SettingKeys.ScanMode), out var m) ? (int)m : 0;
        TileSizeIndex = (int)TileSizeService.Current;
        StrongThreshold = _options.StrongMatchThreshold;
        ClusterThreshold = _options.ClusterThreshold;
        ModelStatus = _embedder.IsAvailable ? $"Recognition model: {_embedder.ModelVersion} · {_embedder.Dimensions}-dimensional, runs on this device" : "Recognition model not loaded";
        await RefreshStatsAsync();
        _loading = false;
        _ = RefreshStorageAsync();
    }

    private async Task RefreshStatsAsync()
    {
var ph = await _photos.CountAsync(); var fc = await _faces.CountAsync(); var pp = await _persons.CountAsync();
        PhotoTotal = ph.ToString("N0"); FaceTotal = fc.ToString("N0"); PeopleTotal = pp.ToString("N0");
        Stats = $"{ph:N0} photos indexed · {fc:N0} faces · {pp:N0} people";
    }

    /// <summary>How much space the app uses on this device: the database, the small cached pictures, and any photos you imported with the picker.</summary>
    private async Task RefreshStorageAsync()
    {
        var (db, faces, photos, picked) = await Task.Run(() => (
            new[] { AppPaths.Database, AppPaths.Database + "-wal", AppPaths.Database + "-shm" }.Where(File.Exists).Sum(f => new FileInfo(f).Length),
            StorageSize.DirSize(AppPaths.FaceThumbs), StorageSize.DirSize(AppPaths.PhotoThumbs), StorageSize.DirSize(AppPaths.Picked)));
        DbSize = StorageSize.FormatBytes(db); FaceThumbSize = StorageSize.FormatBytes(faces); PhotoThumbSize = StorageSize.FormatBytes(photos); PickedSize = StorageSize.FormatBytes(picked);
        HasPicked = picked > 0;
        TotalSize = StorageSize.FormatBytes(db + faces + photos + picked);
    }

    partial void OnThemeIndexChanged(int value) { if (!_loading) _theme.Apply(value == 0 ? ThemeChoice.Dark : ThemeChoice.Light); }
    partial void OnModeIndexChanged(int value) { if (!_loading) _ = _settings.SetAsync(SettingKeys.ScanMode, ((ScanMode)value).ToString()); }
    partial void OnTileSizeIndexChanged(int value) { if (!_loading) TileSizeService.Current = (TileSize)value; }

    partial void OnStrongThresholdChanged(double value)
    {
        if (_loading) return;
        _options.StrongMatchThreshold = (float)value;
        _options.PossibleMatchThreshold = (float)Math.Max(0.2, value - 0.13);
        _ = _settings.SetFloatAsync(SettingKeys.StrongThreshold, (float)value);
    }

    partial void OnClusterThresholdChanged(double value)
    {
        if (_loading) return;
        _options.ClusterThreshold = (float)value;
        _ = _settings.SetFloatAsync(SettingKeys.ClusterThreshold, (float)value);
    }

    [RelayCommand]
    private async Task RebuildAsync()
    {
        var ok = await Shell.Current.DisplayAlertAsync("Rebuild face index",
            "Every photo will be scanned again. Names you've given are kept only if you haven't deleted data — new groups may need re-naming.", "Rebuild", "Cancel");
        if (!ok) return;
        _scanner?.Cancel();
        await _photos.MarkAllStaleAsync();
        await RefreshStatsAsync();
        await Shell.Current.GoToAsync("//Scan");
    }

    [RelayCommand]
    private async Task DeleteAllAsync()
    {
        var ok = await Shell.Current.DisplayAlertAsync("Delete face recognition data",
            "This permanently removes all face data, names, groups and cached thumbnails from this device. Your photos are not touched.",
            "Delete", "Cancel");
        if (!ok) return;
        _scanner?.Cancel();
        await Task.Delay(300);
        await _db.ResetAsync();
        await _thumbs.DeleteAllAsync();
        await RefreshStatsAsync();
        _ = RefreshStorageAsync();
        await Shell.Current.DisplayAlertAsync("Done", "All face recognition data was deleted.", "OK");
    }
}
