using FaceVault.App.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.Services;
using FaceVault.Core.Data;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class SettingsViewModel : BusyViewModel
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
    private readonly EmbeddingModelSpec _model;
    private bool _loading;
    private readonly PremiumState _premium; private readonly PurchaseService _store; private readonly FreeTierService _gate;

    // ---- plan ---------------------------------------------------------------------------------------------
    public bool ShowPlanCard => !OperatingSystem.IsWindows();
    public string PlanTitle => _premium.IsPremium ? "FaceVault — full version" : "FaceVault — free version";
    public string PlanDetail => _premium.IsPremium ? "Everything is unlocked. Thank you for supporting FaceVault."
        : $"Free: scan {_gate.Limits.MaxScannedPhotos} photos and work with your {_gate.Limits.MaxPeople} most-photographed people.";
    public bool IsFree => !_premium.IsPremium;
    [RelayCommand] private Task UnlockAsync() => Paywall.OpenAsync();
    [RelayCommand] private async Task RestorePurchaseAsync()
    {
        var r = await _store.RestoreAsync();
        _gate.Invalidate();
        OnPropertyChanged(nameof(PlanTitle)); OnPropertyChanged(nameof(PlanDetail)); OnPropertyChanged(nameof(IsFree));
        await Shell.Current.AlertAsync("Restore purchase", r.Message, "OK");
    }
#if DEBUG
    public bool ShowDebugPremium => true;
    public bool SimulateFull { get => _premium.Simulated; set { _premium.Simulated = value; _gate.Invalidate(); OnPropertyChanged(); OnPropertyChanged(nameof(PlanTitle)); OnPropertyChanged(nameof(PlanDetail)); OnPropertyChanged(nameof(IsFree)); } }
#else
    public bool ShowDebugPremium => false;
    public bool SimulateFull { get; set; }
#endif

    public SettingsViewModel(ThemeService theme, SettingsRepository settings, FaceDatabase db, IPhotoThumbnailStore thumbs,
        PhotoRepository photos, FaceRepository faces, PersonRepository persons, RecognitionOptions options,
        Core.Services.ScanCoordinator scanner, IFaceEmbedder embedder, EmbeddingModelSpec model,
        PremiumState premium, PurchaseService store, FreeTierService gate)
    {
        _premium = premium; _store = store; _gate = gate;
        premium.Changed += () => OnPropertyChanged(nameof(PlanTitle));
        _model = model;
        _theme = theme; _settings = settings; _db = db; _thumbs = thumbs; _photos = photos; _faces = faces;
        _persons = persons; _options = options; _scanner = scanner; _embedder = embedder;
    }

    // Development switch between recognition models (hidden in Release builds, where only the commercially usable model runs).
#if DEBUG
    public bool ShowModelPicker => true;
#else
    public bool ShowModelPicker => false;
#endif
    public string[] ModelNames { get; } = EmbeddingModels.All.Select(m => m.DisplayName).ToArray();
    [ObservableProperty] private int modelIndex;
    [ObservableProperty] private string modelSwitchNote = "";
    partial void OnModelIndexChanged(int value)
    {
        if (_loading || value < 0 || value >= EmbeddingModels.All.Count) return;
        var pick = EmbeddingModels.All[value];
        Preferences.Default.Set(MauiProgram.ModelPrefKey, pick.Id);
        ModelSwitchNote = pick.Id == _model.Id ? "" : $"Switched to {pick.DisplayName}. Quit and reopen the app, then run Scan to re-process faces. Names you set are kept; scores and groups are recomputed.";
    }

    public string[] Themes { get; } = ["Dark", "Light"];
    public string[] Modes { get; } = ["Balanced", "Fast", "Saver"];
    public string[] TileSizes { get; } = TileSizeScale.Labels;
    public string[] DateViewModes { get; } = ["Continuous scroll", "Years/months/days"];
    public string[] DateGranularities { get; } = ["By day", "By month"];

    [ObservableProperty] private int themeIndex;
    [ObservableProperty] private int modeIndex;
    [ObservableProperty] private int tileSizeIndex;
    [ObservableProperty] private int dateViewModeIndex;
    [ObservableProperty] private int dateGranularityIndex;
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
        DateViewModeIndex = await _settings.GetAsync(SettingKeys.DateBrowseMode) == "DrillDown" ? 1 : 0;
        DateGranularityIndex = await _settings.GetAsync(SettingKeys.DateGranularity) == "Month" ? 1 : 0;
        // Show what is picked (saved), which may differ from the model running until the app restarts.
        var savedId = Preferences.Default.Get(MauiProgram.ModelPrefKey, _model.Id);
        ModelIndex = Math.Max(0, EmbeddingModels.All.ToList().FindIndex(m => m.Id == savedId));
        ModelSwitchNote = savedId == _model.Id ? "" : $"Switched to {EmbeddingModels.ById(savedId).DisplayName}. Quit and reopen the app, then run Scan to re-process faces.";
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
        if (!_gate.IsPremium) { ph = Math.Min(ph, _gate.Limits.MaxScannedPhotos); pp = (await _persons.GetSummariesAsync()).Count(x => x.FaceCount > 0); }   // free version: same numbers as the other tabs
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
    partial void OnDateViewModeIndexChanged(int value) { if (!_loading) _ = _settings.SetAsync(SettingKeys.DateBrowseMode, value == 1 ? "DrillDown" : "Continuous"); }
    partial void OnDateGranularityIndexChanged(int value) { if (!_loading) _ = _settings.SetAsync(SettingKeys.DateGranularity, value == 1 ? "Month" : "Day"); }

    partial void OnStrongThresholdChanged(double value)
    {
        if (_loading) return;
        _options.StrongMatchThreshold = (float)value;
        _options.PossibleMatchThreshold = (float)Math.Max(0.2, value - 0.13);
        _ = _settings.SetFloatAsync(_model.SettingKey(SettingKeys.StrongThreshold), (float)value);
    }

    partial void OnClusterThresholdChanged(double value)
    {
        if (_loading) return;
        _options.ClusterThreshold = (float)value;
        _ = _settings.SetFloatAsync(_model.SettingKey(SettingKeys.ClusterThreshold), (float)value);
    }

    [RelayCommand]
    private async Task RebuildAsync()
    {
        var ok = await Shell.Current.AlertAsync("Rebuild face index",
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
        var ok = await Shell.Current.AlertAsync("Delete face recognition data",
            "This permanently removes all face data, names, groups and cached thumbnails from this device. Your photos are not touched.",
            "Delete", "Cancel");
        if (!ok) return;
        _scanner?.Cancel();
        await Task.Delay(300);
        await _db.ResetAsync();
        await _thumbs.DeleteAllAsync();
        await RefreshStatsAsync();
        _ = RefreshStorageAsync();
        await Shell.Current.AlertAsync("Done", "All face recognition data was deleted.", "OK");
    }
}
