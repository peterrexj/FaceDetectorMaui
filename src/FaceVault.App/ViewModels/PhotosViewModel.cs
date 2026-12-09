using FaceVault.App.Controls;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.Services;
using FaceVault.Core.Data;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class PhotoItem : ObservableObject
{
    public required string PhotoId { get; init; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsComplete), nameof(FaceCountText))] private int faceCount;
    /// <summary>On a person's page: this person's face in the photo, shown as a small badge on the tile.</summary>
    public ImageSource? PersonFace { get; init; }
    /// <summary>Faces the user has confirmed (named) in this photo.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsComplete), nameof(FaceCountText))] private int resolvedCount;
    public bool IsComplete => FaceCount > 0 && ResolvedCount >= FaceCount;
    public string FaceCountText
    {
        get
        {
            var faces = FaceCount == 1 ? "1 face" : $"{FaceCount} faces";
            return IsComplete ? (FaceCount == 1 ? "✓ 1 face · named" : $"✓ {FaceCount} faces · all named")
                 : ResolvedCount > 0 ? $"{faces} · {ResolvedCount} named" : faces;
        }
    }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private ImageSource? thumbnail;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private bool failed;
    public bool IsLoading => Thumbnail == null && !Failed;
}

public enum DateLevel { Years, Months, Days }

/// <summary>One row in the year/month/day browser: a year, a month within a year, or a specific day.</summary>
public sealed record DateRowItem(string Label, int Count, DateLevel Level, int Year, int Month, DateTime Day);

/// <summary>One section of the continuous "browse by date" scroll: a header label and its photos.</summary>
public sealed class PhotoGroup(string header) : ObservableCollection<PhotoItem>
{
    public string Header { get; } = header;
}

/// <summary>One folder card: a folder (album/bucket), how many photos it has, and a cover photo once one has loaded.</summary>
public sealed partial class FolderRowItem(string id, string name, int count) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public int Count { get; } = count;
    public string CountText => Count == 1 ? "1 photo" : $"{Count:N0} photos";
    [ObservableProperty] private ImageSource? cover;
}

/// <summary>An entry in the date jump list beside the continuous scroll: a year, or a month within it.</summary>
public sealed record DateJumpItem(string Label, bool IsYear, PhotoGroup Target);

public sealed partial class PhotosViewModel(
    PhotoRepository photos, PhotoImageService images, IPhotoLibrary library, FaceRepository faces, PersonRepository persons, SettingsRepository settings, FreeTierService gate) : BusyViewModel
{
    [ObservableProperty] private bool hasHiddenPhotos;
    [ObservableProperty] private string hiddenText = "";
    [CommunityToolkit.Mvvm.Input.RelayCommand] private Task UnlockAsync() => FaceVault.App.Services.Paywall.OpenAsync("Seeing all your scanned photos");

    /// <summary>Free version: the library holds more scanned photos than the free version shows.</summary>
    private async Task RefreshHiddenAsync()
    {
        var scanned = gate.IsPremium ? 0 : await photos.CountAsync(PhotoScanStatus.Scanned);
        var hidden = Math.Max(0, scanned - gate.Limits.MaxScannedPhotos);
        HasHiddenPhotos = hidden > 0;
        HiddenText = $"The free version shows your first {gate.Limits.MaxScannedPhotos:N0} scanned photos. {hidden:N0} more {(hidden == 1 ? "is" : "are")} hidden. Unlock FaceVault to see them all.";
    }
    public ObservableCollection<PhotoItem> Items { get; } = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowFilterRow))] private bool isEmpty = true;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? message;
    [ObservableProperty] private string photoCount = "0";
    [ObservableProperty] private string faceCount = "0";
    [ObservableProperty] private string namedCount = "0";
    [ObservableProperty] private string peopleTotal = "0";
    /// <summary>"89 faces · 16 photos · 0 named" under the page title (replaces the collage card).</summary>
    [ObservableProperty] private string statsLine = "";

    private const int PageSize = 45;
    [ObservableProperty] private bool isLoadingMore;
    /// <summary>All / Needs tagging / Tagged — see <see cref="PhotoTagFilter"/>. Persisted across launches.</summary>
    [ObservableProperty] private int tagFilterIndex = Preferences.Default.Get("photos_tag_filter", 0);
    public string[] TagFilters { get; } = ["All", "Needs tagging", "Tagged"];
    private PhotoTagFilter Filter => (PhotoTagFilter)Math.Clamp(TagFilterIndex, 0, 2);
    [ObservableProperty] private string emptyText = "Photos you tag or scan will appear here.";
    /// <summary>The row stays when the filter hides everything, so it can be switched back to All.</summary>
    public bool ShowFilterRow => !IsEmpty || Filter != PhotoTagFilter.All;
    partial void OnTagFilterIndexChanged(int value)
    {
        Preferences.Default.Set("photos_tag_filter", value);
        OnPropertyChanged(nameof(ShowFilterRow));
        Items.Clear(); _allLoaded = false;
        _ = RefreshCurrentViewAsync();
    }

    /// <summary>Re-runs whichever browse mode is currently active (All / Date / Folder), e.g. after the tag filter changes.</summary>
    private Task RefreshCurrentViewAsync()
    {
        if (IsBrowseByFolder) return SelectedFolderId != null ? OpenFolderAsync(new FolderRowItem(SelectedFolderId, FolderBreadcrumb, 0)) : SetBrowseByFolderAsync();
        if (IsBrowseByDate) return DateContinuousMode ? LoadContinuousDateAsync() : (SelectedDay != null ? LoadDayPhotosAsync(SelectedDay.Value) : Task.CompletedTask);
        return LoadAsync();
    }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(EmptyPhotosText))] private bool isLoadingView;
    public string EmptyPhotosText => IsLoadingView ? "Loading photos…" : "No photos yet.";
    private bool _allLoaded, _loadingMore;
    private CancellationTokenSource? _thumbCts;

    // --- Browse by date: either a continuous scroll with sticky-style section headers (default), or the
    // year → month → day drill-down, both built from FaceVault.Core.Models.PhotoDateTree. Pick in Settings. ---
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowDateBrowser), nameof(ShowDateContinuous), nameof(CanGoBackInDate), nameof(IsBrowseAll))] private bool isBrowseByDate;
    public bool IsBrowseAll => !IsBrowseByDate && !IsBrowseByFolder;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowDateBrowser), nameof(ShowDateContinuous))] private bool dateContinuousMode = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowDateBrowser), nameof(CanGoBackInDate))] private int? selectedYear;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowDateBrowser), nameof(CanGoBackInDate))] private int? selectedMonth;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowDateBrowser), nameof(CanGoBackInDate))] private DateTime? selectedDay;
    [ObservableProperty] private string dateBreadcrumb = "Date";
    public ObservableCollection<DateRowItem> DateRows { get; } = [];
    public ObservableCollection<PhotoGroup> ContinuousGroups { get; } = [];
    public ObservableCollection<DateJumpItem> DateJumps { get; } = [];
    /// <summary>The page scrolls its continuous date list to this group (a view concern, so it's an event).</summary>
    public event Action<PhotoGroup>? JumpRequested;
    [RelayCommand] private void JumpToDate(DateJumpItem item) => JumpRequested?.Invoke(item.Target);
    private IReadOnlyList<Core.Models.YearBucket> _yearBuckets = [];
    public bool ShowDateContinuous => IsBrowseByDate && DateContinuousMode;
    public bool ShowDateBrowser => IsBrowseByDate && !DateContinuousMode && SelectedDay == null;
    public bool CanGoBackInDate => IsBrowseByDate && !DateContinuousMode && (SelectedYear != null || SelectedDay != null);

    // --- Browse by folder: a flat list of folders/albums, tap one to see its photos. Only offered when the
    // library actually has more than one. Independent of the scan folder filter (Settings → Choose folders). ---
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowFolderList), nameof(IsBrowseAll))] private bool isBrowseByFolder;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowFolderList))] private string? selectedFolderId;
    [ObservableProperty] private string folderBreadcrumb = "Folders";
    [ObservableProperty] private bool hasMultipleFolders;
    [ObservableProperty] private bool showingHiddenFolders;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasHiddenFolders))] private int hiddenFolderCount;
    public bool HasHiddenFolders => HiddenFolderCount > 0;
    public ObservableCollection<FolderRowItem> FolderRows { get; } = [];
    private IReadOnlyList<Core.Models.PhotoFolder> _allFolders = [];
    private bool _foldersChecked;
    public bool ShowFolderList => IsBrowseByFolder && SelectedFolderId == null;

    public bool ShowPhotoGrid => (!IsBrowseByDate && !IsBrowseByFolder)
        || (IsBrowseByDate && !DateContinuousMode && SelectedDay != null)
        || (IsBrowseByFolder && SelectedFolderId != null);

    [RelayCommand]
    private async Task SetBrowseAllAsync()
    {
        _dateLoadToken++; IsBrowseByDate = false; IsBrowseByFolder = false;
        SelectedYear = null; SelectedMonth = null; SelectedDay = null; SelectedFolderId = null;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SetBrowseByDateAsync()
    {
        _thumbCts?.Cancel();
        IsBrowseByDate = true; IsBrowseByFolder = false; SelectedFolderId = null;
        DateContinuousMode = await settings.GetAsync(SettingKeys.DateBrowseMode) != "DrillDown";
        if (DateContinuousMode) await LoadContinuousDateAsync();
        else
        {
            _yearBuckets = Core.Models.PhotoDateTree.Build(await photos.GetFaceDatesAsync());
            ShowYears();
        }
    }

    private int _dateLoadToken;
    private Services.Perf? _perf;

    private async Task LoadContinuousDateAsync()
    {
        var token = ++_dateLoadToken;
        _perf = new Services.Perf("Photos/Date");
        IsLoadingView = true;
        ContinuousGroups.Clear(); DateJumps.Clear();
        try { await LoadContinuousDateCoreAsync(token); }
        finally { if (token == _dateLoadToken) IsLoadingView = false; }
    }

    private async Task LoadContinuousDateCoreAsync(int token)
    {
        var granularity = await settings.GetAsync(SettingKeys.DateGranularity) == "Month" ? Core.Models.DateGranularity.Month : Core.Models.DateGranularity.Day;
        _perf?.Step($"settings read (filter={Filter})");
        var filter = Filter;
        // query + grouping run off the UI thread; the screen is already showing "Loading photos…"
        var (list, resolution, groups) = await Task.Run(async () =>
        {
            var l = await photos.GetAllWithFacesAsync(filter);
            _perf?.Step($"query photos ({l.Count} rows)");
            var r = await photos.GetResolutionAsync();
            _perf?.Step($"query resolution ({r.Count} rows)");
            var g = Core.Models.PhotoDateTree.BuildContinuous(l.Select(p => (p.Id, p.DateCreated)), granularity);
            _perf?.Step($"group by date ({g.Count} groups)");
            return (l, r, g);
        });
        _perf?.Step("back on UI thread");
        if (token != _dateLoadToken || PageToken.IsCancellationRequested) return;   // switched views / left the page meanwhile
        var byId = list.ToDictionary(p => p.Id);
        int? lastYear = null; (int, int)? lastMonth = null;
        foreach (var g in groups)
        {
            var pg = new PhotoGroup(g.Header);
            foreach (var id in g.PhotoIds) pg.Add(Make(byId[id], resolution));
            ContinuousGroups.Add(pg);
            if (ContinuousGroups.Count % 8 == 0) { await Task.Yield(); if (token != _dateLoadToken) return; }
            // Jump list (wide screens): each year, then each month within it, pointing at its first group.
            var d = byId[g.PhotoIds[0]].DateCreated;
            if (d.Year != lastYear) { DateJumps.Add(new DateJumpItem(d.Year.ToString(), true, pg)); lastYear = d.Year; }
            if ((d.Year, d.Month) != lastMonth) { DateJumps.Add(new DateJumpItem(d.ToString("MMMM"), false, pg)); lastMonth = (d.Year, d.Month); }
        }
        _perf?.Step($"built {ContinuousGroups.Count} groups on UI");
        _allLoaded = true;
        _ = FillThumbnailsAsync(ContinuousGroups.SelectMany(g => (IEnumerable<PhotoItem>)g));
    }

    /// <summary>Checked once per page visit (not every reload): whether the Folder chip is worth showing at all.</summary>
    private async Task EnsureFoldersCheckedAsync()
    {
        if (_foldersChecked) return;
        _foldersChecked = true;
        try { _allFolders = await library.GetFoldersAsync(); HasMultipleFolders = _allFolders.Count > 1; }
        catch { _allFolders = []; HasMultipleFolders = false; }
    }

    [RelayCommand]
    private async Task SetBrowseByFolderAsync()
    {
        _thumbCts?.Cancel(); _dateLoadToken++;
        IsBrowseByDate = false; IsBrowseByFolder = true; SelectedFolderId = null; ShowingHiddenFolders = false;
        IsLoadingView = true;
        try { await EnsureFoldersCheckedAsync(); await LoadFolderRowsAsync(); }
        finally { IsLoadingView = false; }
    }

    private async Task<HashSet<string>> GetHiddenFolderIdsAsync()
        => (await settings.GetAsync(SettingKeys.HiddenFolders) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();

    private async Task LoadFolderRowsAsync()
    {
        var hidden = await GetHiddenFolderIdsAsync();
        HiddenFolderCount = _allFolders.Count(f => hidden.Contains(f.Id));
        FolderBreadcrumb = ShowingHiddenFolders ? "Hidden folders" : "Folders";
        HiddenToggleText = ShowingHiddenFolders ? "Show all folders" : $"Hidden folders ({HiddenFolderCount})";
        FolderRows.Clear();
        var source = _allFolders.Where(f => hidden.Contains(f.Id) == ShowingHiddenFolders);
        foreach (var f in source.OrderByDescending(f => f.Count)) FolderRows.Add(new FolderRowItem(f.Id, f.Name, f.Count));
        _ = LoadFolderCoversAsync(FolderRows.ToList());
    }

    /// <summary>A cover photo per folder card, preferring a photo with faces. Loaded after the cards are on screen.</summary>
    private async Task LoadFolderCoversAsync(List<FolderRowItem> rows)
    {
        try
        {
            var withFaces = (await photos.GetAllWithFacesAsync()).Select(p => p.Id).ToHashSet();
            foreach (var row in rows)
            {
                if (!FolderRows.Contains(row)) return;   // the list was rebuilt meanwhile
                try
                {
                    var ids = await library.GetPhotoIdsInFolderAsync(row.Id);
                    var pick = ids.FirstOrDefault(withFaces.Contains) ?? ids.FirstOrDefault();
                    if (pick != null && await images.GetThumbnailPathAsync(pick) is { } path) row.Cover = ImageSource.FromFile(path);
                }
                catch { /* a missing cover just leaves the placeholder */ }
            }
        }
        catch { }
    }

    [ObservableProperty] private string hiddenToggleText = "";

    /// <summary>The ⋯ on a folder card.</summary>
    [RelayCommand]
    private async Task FolderMenuAsync(FolderRowItem row)
    {
        var action = ShowingHiddenFolders ? "Show in this list again" : "Hide from this list";
        var choice = await Shell.Current.SheetAsync(row.Name, "Cancel", null, action);
        if (choice == action) await ToggleFolderHiddenAsync(row);
    }

    /// <summary>"Hidden folders (N)" at the top of the list: swaps the list to show only hidden folders, so they can be unhidden.</summary>
    [RelayCommand]
    private async Task ToggleShowHiddenFoldersAsync()
    {
        ShowingHiddenFolders = !ShowingHiddenFolders;
        await LoadFolderRowsAsync();
    }

    /// <summary>Quick filter, not a scan setting: hides a folder from this browsing list only — never affects what gets scanned.</summary>
    [RelayCommand]
    private async Task ToggleFolderHiddenAsync(FolderRowItem row)
    {
        var hidden = await GetHiddenFolderIdsAsync();
        if (!hidden.Remove(row.Id)) hidden.Add(row.Id);
        await settings.SetAsync(SettingKeys.HiddenFolders, string.Join(',', hidden));
        await LoadFolderRowsAsync();
    }

    [RelayCommand]
    private async Task OpenFolderAsync(FolderRowItem row)
    {
        SelectedFolderId = row.Id; FolderBreadcrumb = row.Name;
        var ids = (await library.GetPhotoIdsInFolderAsync(row.Id)).ToHashSet();
        var all = await photos.GetAllWithFacesAsync(Filter);
        var resolution = await photos.GetResolutionAsync();
        Items.Clear();
        foreach (var p in all.Where(p => ids.Contains(p.Id))) Items.Add(Make(p, resolution));
        _allLoaded = true;
        _ = FillThumbnailsAsync();
    }

    [RelayCommand]
    private async Task FolderBackAsync()
    {
        if (SelectedFolderId == null) return;
        SelectedFolderId = null;
        await SetBrowseByFolderAsync();
    }

    private static string MonthName(int m) => new DateTime(2000, m, 1).ToString("MMMM");

    private void ShowYears()
    {
        SelectedYear = null; SelectedMonth = null; SelectedDay = null;
        DateBreadcrumb = "Date";
        DateRows.Clear();
        foreach (var y in _yearBuckets) DateRows.Add(new DateRowItem(y.Year.ToString(), y.Count, DateLevel.Years, y.Year, 0, default));
    }

    private void ShowMonths(int year)
    {
        SelectedYear = year; SelectedMonth = null; SelectedDay = null;
        DateBreadcrumb = year.ToString();
        var yb = _yearBuckets.First(y => y.Year == year);
        DateRows.Clear();
        foreach (var m in yb.Months) DateRows.Add(new DateRowItem(MonthName(m.Month), m.Count, DateLevel.Months, year, m.Month, default));
    }

    private void ShowDays(int year, int month)
    {
        SelectedYear = year; SelectedMonth = month; SelectedDay = null;
        DateBreadcrumb = $"{MonthName(month)} {year}";
        var mb = _yearBuckets.First(y => y.Year == year).Months.First(m => m.Month == month);
        DateRows.Clear();
        foreach (var d in mb.Days) DateRows.Add(new DateRowItem(d.Date.ToString("MMM d"), d.Count, DateLevel.Days, year, month, d.Date));
    }

    [RelayCommand]
    private async Task OpenDateRowAsync(DateRowItem row)
    {
        switch (row.Level)
        {
            case DateLevel.Years: ShowMonths(row.Year); break;
            case DateLevel.Months: ShowDays(row.Year, row.Month); break;
            case DateLevel.Days:
                SelectedDay = row.Day;
                DateBreadcrumb = row.Day.ToString("MMMM d, yyyy");
                await LoadDayPhotosAsync(row.Day);
                break;
        }
    }

    [RelayCommand]
    private void DateBack()
    {
        if (SelectedDay != null) ShowDays(SelectedYear!.Value, SelectedMonth!.Value);
        else if (SelectedMonth != null) ShowMonths(SelectedYear!.Value);
        else if (SelectedYear != null) ShowYears();
    }

    private async Task LoadDayPhotosAsync(DateTime day)
    {
        var list = await photos.GetPhotosByDayAsync(day, limit: 1000, offset: 0);
        var resolution = await photos.GetResolutionAsync();
        Items.Clear();
        foreach (var p in list) Items.Add(Make(p, resolution));
        _allLoaded = true;     // a single day is never paged further
        _ = FillThumbnailsAsync();
    }

    /// <summary>
    /// Shows the first page (or as many as were already loaded) and refreshes it IN PLACE, so coming back from a photo
    /// keeps your scroll position. More photos are fetched as you scroll (<see cref="LoadMoreCommand"/>), so a library of thousands stays light.
    /// </summary>
    public async Task LoadAsync()
    {
        var want = Math.Max(PageSize, Items.Count);
        var list = await photos.GetPhotosWithFacesAsync(want, 0, Filter);
        var resolution = await photos.GetResolutionAsync();
        _allLoaded = list.Count < want;
        var byId = Items.ToDictionary(i => i.PhotoId);
        var changed = list.Count != Items.Count || list.Where((p, i) => Items[i].PhotoId != p.Id).Any();
        if (changed)
        {
            Items.Clear(); byId.Clear();
            foreach (var p in list) Items.Add(Make(p, resolution));
        }
        else foreach (var p in list) { resolution.TryGetValue(p.Id, out var r); var it = byId[p.Id]; it.FaceCount = r?.Total ?? p.FaceCount; it.ResolvedCount = r?.Resolved ?? 0; }
        IsEmpty = Items.Count == 0 && Filter == PhotoTagFilter.All;
        EmptyText = Items.Count != 0 ? "Photos you tag or scan will appear here."
            : Filter == PhotoTagFilter.NeedsTagging ? "Everything is tagged. Switch back to All to see every photo."
            : Filter == PhotoTagFilter.Tagged ? "Nothing fully tagged yet."
            : "Photos you tag or scan will appear here.";
        var withFaces = await photos.CountWithFacesAsync();
        PhotoCount = withFaces.ToString("N0");
        FaceCount = (await faces.CountAsync()).ToString("N0");
        var sums = (await persons.GetSummariesAsync()).Where(x => x.FaceCount > 0).ToList();
        NamedCount = sums.Count(x => x.IsNamed).ToString("N0"); PeopleTotal = sums.Count.ToString("N0");
        await RefreshHiddenAsync();
        StatsLine = withFaces == 0 ? "Tag a photo or scan your library to get started" : $"{FaceCount} faces · {PhotoCount} photos · {NamedCount} named";
        _ = FillThumbnailsAsync();
        _ = EnsureFoldersCheckedAsync();
    }

    private static PhotoItem Make(Core.Data.Entities.PhotoEntity p, Dictionary<string, PhotoResolution> resolution)
    {
        resolution.TryGetValue(p.Id, out var r);
        return new PhotoItem { PhotoId = p.Id, FaceCount = r?.Total ?? p.FaceCount, ResolvedCount = r?.Resolved ?? 0 };
    }

    /// <summary>Next page, called as the list nears its end.</summary>
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_allLoaded || _loadingMore) return;
        _loadingMore = true; IsLoadingMore = true;
        try
        {
            var list = await photos.GetPhotosWithFacesAsync(PageSize, Items.Count, Filter);
            _allLoaded = list.Count < PageSize;
            var resolution = await photos.GetResolutionAsync();
            foreach (var p in list) Items.Add(Make(p, resolution));
            _ = FillThumbnailsAsync();
        }
        finally { _loadingMore = false; IsLoadingMore = false; }
    }

    /// <summary>Thumbnails for items that don't have one yet (cached on disk; new ones are made one at a time).
    /// Defaults to the flat <see cref="Items"/> grid; pass another source (e.g. the continuous date groups) to fill that instead.</summary>
    private async Task FillThumbnailsAsync(IEnumerable<PhotoItem>? source = null)
    {
        _thumbCts?.Cancel();
        var cts = _thumbCts = new CancellationTokenSource();
        var n = 0; var thumbPerf = new Services.Perf("Photos/Thumbnails");
        foreach (var item in (source ?? Items).Where(i => i.Thumbnail == null).ToList())
        {
            if (cts.IsCancellationRequested) { thumbPerf.Step($"cancelled after {n}"); return; }
            if (PageToken.IsCancellationRequested) { WasInterrupted = true; return; }
            var path = await images.GetThumbnailPathAsync(item.PhotoId);
            if (path != null) item.Thumbnail = ImageSource.FromFile(path); else item.Failed = true;
            if (++n % 12 == 0) { await Task.Yield(); if (n % 120 == 0) thumbPerf.Step($"{n} thumbnails"); }
        }
        thumbPerf.Step($"done {n}");
    }

    [RelayCommand]
    private async Task PickPhotoAsync()
    {
        try
        {
            Message = null;
            var file = await MediaPicker.Default.PickPhotoAsync(new MediaPickerOptions { Title = "Choose a photo" });
            if (file == null) return;
            IsBusy = true;
            var photo = await CompositePhotoLibrary.ImportAsync(file);
            if (await photos.GetAsync(photo.Id) == null)   // already known → keep its faces, names and scan state
                await photos.UpsertAsync(new FaceVault.Core.Data.Entities.PhotoEntity
                {
                    Id = photo.Id, FileName = photo.FileName, Width = photo.Width, Height = photo.Height,
                    DateCreated = photo.DateCreated, DateModified = photo.DateModified, ScanStatus = (int)PhotoScanStatus.Pending
                });
            await OpenAsync(photo.Id);
        }
        catch (Exception ex) { Message = "Couldn't open that photo. " + ex.Message; }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private Task OpenPhotoAsync(PhotoItem item) => OpenAsync(item.PhotoId);

    private static Task OpenAsync(string photoId)
        => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = photoId });
}
