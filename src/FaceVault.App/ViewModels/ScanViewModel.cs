using CommunityToolkit.Mvvm.ComponentModel;
using FaceVault.App.Services;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class ScanViewModel : ObservableObject
{
    private readonly ScanCoordinator _scanner;
    private readonly IPhotoLibrary _library;
    private readonly SettingsRepository _settings;
    private readonly PhotoRepository _photos;
    private readonly IFaceEmbedder _embedder;
    private readonly PersonRepository _people;
    private readonly FaceRepository _faces;
    private readonly MergeSuggestionService _merges;
    private readonly QuickConfirmService _quick;
    private readonly FreeTierService _gate;
    [ObservableProperty] private bool hasLimitCard;
    [ObservableProperty] private string limitText = "";
    [RelayCommand] private Task UnlockAsync() => Paywall.OpenAsync("Scanning your whole library");

    /// <summary>Free version: after the photo allowance is used, offer the upgrade instead of silently stopping.</summary>
    private async Task RefreshLimitAsync(bool? reached = null)
    {
        if (_gate.IsPremium) { HasLimitCard = false; return; }
        var scanned = await _photos.CountAsync(PhotoScanStatus.Scanned);
        var total = await _photos.CountAsync();
        var hit = reached ?? (await _gate.ScanAllowanceAsync() <= 0 && total > scanned);
        HasLimitCard = hit;
        var rest = Math.Max(0, total - scanned);
        LimitText = $"The free version scans the first {_gate.Limits.MaxScannedPhotos:N0} photos. " + (rest > 0 ? $"{rest:N0} more are waiting. " : "") + "Unlock FaceVault to scan your whole library.";
    }
    [ObservableProperty] private bool hasQuickConfirm;
    [ObservableProperty] private string quickConfirmText = "";
    [RelayCommand] private Task QuickConfirmAsync() => Shell.Current.GoToAsync("quickconfirm");

    public ScanViewModel(ScanCoordinator scanner, IPhotoLibrary library, SettingsRepository settings, PhotoRepository photos, IFaceEmbedder embedder,
        PersonRepository people, FaceRepository faces, MergeSuggestionService merges, QuickConfirmService quick, FreeTierService gate)
    {
        _gate = gate; gate.Changed += () => MainThread.BeginInvokeOnMainThread(async () => await RefreshLimitAsync());
        _scanner = scanner; _library = library; _settings = settings; _photos = photos; _embedder = embedder; _people = people; _faces = faces; _merges = merges; _quick = quick;
        _scanner.ProgressChanged += p => MainThread.BeginInvokeOnMainThread(() => Apply(p));
    }

    [ObservableProperty] private double progress;
    [ObservableProperty] private string headline = "Ready to scan";
    [ObservableProperty] private string counts = "";
    [ObservableProperty] private string facesText = "Faces found: 0";
    [ObservableProperty] private string peopleText = "People discovered: 0";
    [ObservableProperty] private string speedText = "";
    [ObservableProperty] private string? permissionNote;
    [ObservableProperty] private string? modelNote;
    [ObservableProperty] private string? currentFile;
    [ObservableProperty] private bool isRunning;
    [ObservableProperty] private bool isPaused;
    [ObservableProperty] private bool canStart = true;
    [ObservableProperty] private bool hasFailures;

    // What is on screen depends on what the scan is doing: while it runs only the live progress and Pause/Stop are shown;
    // everything that is about "the library at rest" (folders, summary, retry, permission, help) waits until it stops.
    public bool ShowFolderCard => HasFolders && !IsRunning;
    public bool ShowSummaryCard => HasSummary && !IsRunning;
    public bool ShowPermissionCard => !string.IsNullOrEmpty(PermissionNote) && !IsRunning;
    public bool ShowModelCard => !string.IsNullOrEmpty(ModelNote) && !IsRunning;
    public bool ShowHelp => !IsRunning;
    private void RaiseVisibility()
    {
        OnPropertyChanged(nameof(ShowFolderCard)); OnPropertyChanged(nameof(ShowSummaryCard)); OnPropertyChanged(nameof(ShowPermissionCard));
        OnPropertyChanged(nameof(ShowModelCard)); OnPropertyChanged(nameof(ShowHelp));
    }
    partial void OnIsRunningChanged(bool value) => RaiseVisibility();
    partial void OnHasFoldersChanged(bool value) => RaiseVisibility();
    partial void OnHasSummaryChanged(bool value) => RaiseVisibility();
    partial void OnPermissionNoteChanged(string? value) => RaiseVisibility();
    partial void OnModelNoteChanged(string? value) => RaiseVisibility();
    // Summary of the library after a scan (information only; the retry button lives here too).
    [ObservableProperty] private bool hasSummary;
    [ObservableProperty] private string summaryTitle = "";
    [ObservableProperty] private string summaryLine = "";
    [ObservableProperty] private string failureLine = "";
    private int _baseFaces;
    [ObservableProperty] private string scannedValue = "0";
    [ObservableProperty] private string facesValue = "0";
    [ObservableProperty] private string peopleValue = "0";
    [ObservableProperty] private string subtitle = "Find the people in your photo library";
    [ObservableProperty] private string startText = "Start scan";
    [ObservableProperty] private string bigValue = "0";
    [ObservableProperty] private string heroSub = "photos scanned";
    [ObservableProperty] private string toNameValue = "0";
    [ObservableProperty] private bool showResult;
    [ObservableProperty] private string resultText = "";
    [ObservableProperty] private string resultTone = "FaceAppSuccess";
    [ObservableProperty] private bool showNextSteps;
    [ObservableProperty] private string nextStepsTitle = "";
    [ObservableProperty] private string nextStepsDetail = "";
    [ObservableProperty] private bool hasUnnamed;
    [ObservableProperty] private bool hasMatches;
    [ObservableProperty] private bool hasUngrouped;
    [ObservableProperty] private string ungroupedText = "";
    [ObservableProperty] private string matchesText = "";
    [ObservableProperty] private string nameButtonText = "Name your people";

    // Which folders get scanned (Android). Hidden on platforms without a folder list.
    [ObservableProperty] private bool hasFolders;
    [ObservableProperty] private string folderSummary = "All photos";
    [ObservableProperty] private bool showAllowAll;
    [RelayCommand] private Task ChooseFoldersAsync() => Shell.Current.GoToAsync("folders");
    /// <summary>Photo access was narrowed to hand-picked photos: open the app's settings page so it can be changed to "Allow all".</summary>
    [RelayCommand] private void AllowAllPhotos() => AppInfo.Current.ShowSettingsUI();

    private async Task ApplyFolderFilterAsync()
    {
        var saved = (await _settings.GetAsync(SettingKeys.ScanFolders) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        _library.FolderFilter = saved.Length == 0 ? null : saved;
        var all = await _library.GetFoldersAsync();
        HasFolders = all.Count > 0 || DeviceInfo.Platform == DevicePlatform.Android || DeviceInfo.Platform == DevicePlatform.WinUI;   // on Android the row is always there, so the feature is easy to find
        FolderSummary = saved.Length == 0 ? "All photos"
            : string.Join(", ", all.Where(f => saved.Contains(f.Id)).Select(f => f.Name).DefaultIfEmpty($"{saved.Length} folders"));
    }

    public async Task RefreshAsync()
    {
        await ApplyFolderFilterAsync();
        ModelNote = _embedder.IsAvailable ? null : "The recognition model isn't available, so faces are detected but not matched.";
        var perm = await _library.CheckPermissionAsync();
        PermissionNote = perm switch
        {
            PhotoPermissionResult.Denied => "Photo access is off. Allow access in Settings so FaceVault can read your library.",
            PhotoPermissionResult.Limited => "FaceVault can only see the photos you picked. To scan a whole folder such as Camera, allow access to all photos.",
            _ => null
        };
        ShowAllowAll = perm != PhotoPermissionResult.Granted;
        var failed = await _photos.CountAsync(PhotoScanStatus.Failed);
        HasFailures = failed > 0;
        if (!_scanner.IsRunning)
        {
            var scanned = await _photos.CountAsync(PhotoScanStatus.Scanned);
            if (!_gate.IsPremium) scanned = Math.Min(scanned, _gate.Limits.MaxScannedPhotos);   // the free version only counts (and shows) its first photos
            var total = await _photos.CountAsync();
            ScannedValue = scanned.ToString("N0"); BigValue = ScannedValue;
            HeroSub = failed > 0 ? $"photos scanned · {failed} failed" : "photos scanned";
            var upToDate = total > 0 && scanned >= total && failed == 0;
            StartText = upToDate ? "Scan for new photos" : scanned > 0 ? "Continue scan" : "Start scan";
            if (Headline == "Ready to scan" && upToDate) Headline = "Library up to date";
            Counts = total > 0 ? $"{scanned:N0} of {total:N0} photos scanned" + (failed > 0 ? $" · {failed} failed" : "") : "";
            Progress = total > 0 ? (double)scanned / total : 0;
            await UpdateSummaryAsync(scanned, total, failed);
            await UpdateNextStepsAsync(scanned);
            await RefreshLimitAsync();
        }
        else Apply(_scanner.Progress);
    }

    private static string Plain(string reason)
    {
        var r = reason.Contains("Asset unavailable") ? "photo couldn't be opened (moved, deleted or not shared with the app)"
              : reason.Contains("OutOfMemory") ? "ran out of memory on a very large photo"
              : reason.Length > 70 ? reason[..70] + "…" : reason;
        return r;
    }

    private async Task UpdateSummaryAsync(int scanned, int total, int failed)
    {
        HasSummary = total > 0 || HasFolders;
        if (total == 0)
        {
            SummaryTitle = "No photos found";
            SummaryLine = DeviceInfo.Platform == DevicePlatform.WinUI ? "FaceVault looked in your Pictures folder and the folders you added. Use Choose folders > Add a folder to point it at your photos."
                : "Nothing to scan yet. Check that FaceVault is allowed to see your photos.";
            FailureLine = ""; return;
        }
        var faces = await _faces.CountAsync();
        var people = _gate.IsPremium ? await _people.CountAsync() : (await _people.GetSummariesAsync()).Count(x => x.FaceCount > 0);
        SummaryTitle = failed == 0 && scanned >= total ? "Everything is scanned" : "Scan summary";
        SummaryLine = $"{scanned:N0} of {total:N0} photos scanned · {faces:N0} faces · {people:N0} people";
        if (failed > 0)
        {
            var why = (await _photos.GetFailureReasonsAsync(2)).Select(r => $"{r.Count:N0} × {Plain(r.Reason)}");
            FailureLine = $"{failed:N0} photo{(failed == 1 ? "" : "s")} couldn't be read: {string.Join("; ", why)}";
        }
        else FailureLine = "";
    }

    /// <summary>After a scan: library totals (not just this run's), and what the user should do next.</summary>
    private async Task UpdateNextStepsAsync(int scanned)
    {
        var faces = await _faces.CountAsync();
        var summaries = await _people.GetSummariesAsync();
        var unnamed = summaries.Count(x => !x.IsNamed);
        var ungrouped = await _faces.CountUnassignedAsync();
        HasUngrouped = ungrouped > 0;
        UngroupedText = ungrouped == 1 ? "1 face not grouped yet · View" : $"{ungrouped:N0} faces not grouped yet · View";
        FacesValue = faces.ToString("N0"); PeopleValue = summaries.Count.ToString("N0");
        Subtitle = faces == 0 ? "Find the people in your photo library" : "Your library, scanned on this device";
        FacesText = $"Faces in your library: {faces:N0}";
        PeopleText = $"People: {summaries.Count:N0}" + (unnamed > 0 ? $" · {unnamed:N0} to name" : "") + (ungrouped > 0 ? $" · {ungrouped:N0} faces not grouped" : "");
        HasUnnamed = unnamed > 0;
        ToNameValue = (unnamed + ungrouped).ToString("N0");
        ShowNextSteps = scanned > 0;
        var toName = unnamed + Math.Min(ungrouped, NamingService.MaxUngrouped);
        NameButtonText = toName > 0 ? $"Start naming · {toName:N0} to go" : "View people";
        NextStepsTitle = faces == 0 ? "No faces found yet" : toName > 0 ? "Next: tell me who's who" : "Everyone is named";
        NextStepsDetail = faces == 0 ? "Photos with clear faces will show up here after a scan."
            : toName > 0 ? "Naming people is what lets the app recognise them in every photo."
            : "New photos will be matched automatically on the next scan.";
        var pending = await _quick.CountAsync();
        HasQuickConfirm = pending > 0;
        QuickConfirmText = pending == 1 ? "1 likely match to confirm" : $"{pending:N0} likely matches to confirm";
        if (summaries.Count >= 2)
        {
            var found = await Task.Run(() => _merges.FindAsync());
            HasMatches = found.Count > 0;
            MatchesText = found.Count == 1 ? "1 person may appear twice" : $"{found.Count} people may appear twice";
        }
        else HasMatches = false;
    }

    [RelayCommand] private Task NamePeopleAsync() => Shell.Current.GoToAsync(HasUnnamed || HasUngrouped ? "naming" : "//People");
    [RelayCommand] private Task ViewUngroupedAsync() => Shell.Current.GoToAsync("unsorted");
    [RelayCommand] private Task ReviewMatchesAsync() => Shell.Current.GoToAsync("merge");

    private void Apply(ScanProgress p)
    {
        if (p.State is ScanState.Running or ScanState.Paused) ShowNextSteps = false;
        IsRunning = p.State is ScanState.Running or ScanState.Paused;
        IsPaused = p.State == ScanState.Paused;
        CanStart = !IsRunning;
        if (p.State is ScanState.Completed or ScanState.Cancelled) _ = RefreshLimitAsync(p.LimitReached);
        Progress = p.PhotosTotal > 0 ? Math.Min(1, (double)p.PhotosProcessed / p.PhotosTotal) : 0;
        Counts = p.PhotosTotal > 0 ? $"{p.PhotosProcessed:N0} / {p.PhotosTotal:N0}" : "";
        FacesText = $"Faces found: {p.FacesFound:N0}";
        PeopleText = $"People discovered: {p.PeopleDiscovered:N0}";
        if (p.State is ScanState.Running or ScanState.Paused)
        {
            BigValue = $"{Progress * 100:0}%"; HeroSub = (Counts + (p.PhotosPerSecond > 0.05 && p.State == ScanState.Running ? $" · {p.PhotosPerSecond:0.0} photos/sec" : "")).Trim();
            ScannedValue = p.PhotosProcessed.ToString("N0"); FacesValue = (_baseFaces + p.FacesFound).ToString("N0"); PeopleValue = p.PeopleDiscovered.ToString("N0");
            ShowResult = false;
            if (p.Phase != null) HeroSub = p.Phase;
            Subtitle = p.Phase != null ? "Almost there — this can take a minute with lots of faces" : p.State == ScanState.Paused ? "Paused — resume any time" : "Keep the app open for the fastest scan";
        }
        else
        {
            (ResultText, ResultTone) = p.State switch
            {
                ScanState.Completed => (p.PhotosProcessed == 0 ? "Nothing new to scan" : $"Scan complete · {p.PhotosProcessed:N0} {(p.PhotosProcessed == 1 ? "photo" : "photos")} checked" + (p.PhotosFailed > 0 ? $" · {p.PhotosFailed:N0} couldn't be read" : ""), p.PhotosFailed > 0 ? "FaceAppWarning" : "FaceAppSuccess"),
                ScanState.Cancelled => ("Scan stopped — progress is saved", "FaceAppWarning"),
                ScanState.Failed => ("Scan stopped by an error — try again", "FaceAppDanger"),
                _ => ("", "FaceAppSuccess")
            };
            ShowResult = ResultText.Length > 0 && !(p.State == ScanState.Completed && p.PhotosProcessed == 0);   // "nothing new" is already said by the summary card
        }
        SpeedText = p.PhotosPerSecond > 0.05 && IsRunning ? $"{p.PhotosPerSecond:0.0} photos/sec" : "";
        CurrentFile = p.CurrentPhoto;
        Headline = p.State switch
        {
            ScanState.Running => p.Phase != null ? "Finishing up" : "Scanning photos",
            ScanState.Paused => "Paused",
            ScanState.Completed => "Scan complete",
            ScanState.Cancelled => "Scan stopped — progress is saved",
            ScanState.Failed => "Scan stopped by an error",
            _ => "Ready to scan"
        };
        if (!IsRunning) _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        await ApplyFolderFilterAsync();
        var perm = await _library.RequestPermissionAsync();
        if (perm == PhotoPermissionResult.Denied) { await RefreshAsync(); return; }
        var mode = Enum.TryParse<ScanMode>(await _settings.GetAsync(SettingKeys.ScanMode), out var m) ? m : ScanMode.Balanced;
        ShowResult = false; ShowNextSteps = false;
        _scanner.RetryFailed = false;
        _baseFaces = await _faces.CountAsync();
        _ = _scanner.StartAsync(mode);
    }

    [RelayCommand]
    private async Task RetryFailedAsync()
    {
        if (_scanner.IsRunning) return;
        ShowResult = false; ShowNextSteps = false;
        _scanner.RetryFailed = true;
        _baseFaces = await _faces.CountAsync();
        _ = _scanner.StartAsync();
        await Task.CompletedTask;
    }

    [RelayCommand] private void Pause() => _scanner.Pause();
    [RelayCommand] private void Resume() => _scanner.Resume();
    [RelayCommand] private void Stop() { Subtitle = "Stopping… finishing the photo in progress"; _scanner.Cancel(); }
}
