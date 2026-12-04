using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.Services;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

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

public sealed partial class PhotosViewModel(
    PhotoRepository photos, PhotoImageService images, IPhotoLibrary library, FaceRepository faces, PersonRepository persons) : ObservableObject
{
    public ObservableCollection<PhotoItem> Items { get; } = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowFilterRow))] private bool isEmpty = true;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? message;
    [ObservableProperty] private string photoCount = "0";
    [ObservableProperty] private string faceCount = "0";
    [ObservableProperty] private string namedCount = "0";
    [ObservableProperty] private string peopleTotal = "0";
    [ObservableProperty] private ImageSource? cover1;
    [ObservableProperty] private ImageSource? cover2;
    [ObservableProperty] private ImageSource? cover3;
    [ObservableProperty] private string heroLine = "";
    [ObservableProperty] private string subtitle = "";

    private const int PageSize = 45;
    [ObservableProperty] private bool isLoadingMore;
    /// <summary>Only photos that still have faces to name; fully tagged ones are hidden.</summary>
    [ObservableProperty] private bool onlyNeedingTags = Preferences.Default.Get("photos_only_needing_tags", false);
    [ObservableProperty] private string emptyText = "Photos you tag or scan will appear here.";
    /// <summary>The row stays when the filter hides everything, so it can be switched back off.</summary>
    public bool ShowFilterRow => !IsEmpty || OnlyNeedingTags;
    [RelayCommand] private void ToggleOnlyNeedingTags() => OnlyNeedingTags = !OnlyNeedingTags;
    partial void OnOnlyNeedingTagsChanged(bool value)
    {
        Preferences.Default.Set("photos_only_needing_tags", value);
        OnPropertyChanged(nameof(ShowFilterRow));
        Items.Clear(); _allLoaded = false;
        _ = LoadAsync();
    }
    private bool _allLoaded, _loadingMore;
    private CancellationTokenSource? _thumbCts;

    // --- Browse by date: a year → month → day drill-down, built from FaceVault.Core.Models.PhotoDateTree. ---
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowDateBrowser), nameof(CanGoBackInDate))] private bool isBrowseByDate;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowDateBrowser), nameof(CanGoBackInDate))] private int? selectedYear;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowDateBrowser), nameof(CanGoBackInDate))] private int? selectedMonth;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPhotoGrid), nameof(ShowDateBrowser), nameof(CanGoBackInDate))] private DateTime? selectedDay;
    [ObservableProperty] private string dateBreadcrumb = "Date";
    public ObservableCollection<DateRowItem> DateRows { get; } = [];
    private IReadOnlyList<Core.Models.YearBucket> _yearBuckets = [];
    public bool ShowDateBrowser => IsBrowseByDate && SelectedDay == null;
    public bool ShowPhotoGrid => !IsBrowseByDate || SelectedDay != null;
    public bool CanGoBackInDate => IsBrowseByDate && (SelectedYear != null || SelectedDay != null);

    [RelayCommand]
    private async Task SetBrowseAllAsync()
    {
        IsBrowseByDate = false; SelectedYear = null; SelectedMonth = null; SelectedDay = null;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task SetBrowseByDateAsync()
    {
        IsBrowseByDate = true;
        _yearBuckets = Core.Models.PhotoDateTree.Build(await photos.GetFaceDatesAsync());
        ShowYears();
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
        var list = await photos.GetPhotosWithFacesAsync(want, 0, OnlyNeedingTags);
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
        IsEmpty = Items.Count == 0 && !OnlyNeedingTags;
        EmptyText = Items.Count == 0 && OnlyNeedingTags ? "Everything is tagged. Turn the switch off to see all photos." : "Photos you tag or scan will appear here.";
        var withFaces = await photos.CountWithFacesAsync();
        PhotoCount = withFaces.ToString("N0");
        FaceCount = (await faces.CountAsync()).ToString("N0");
        var sums = (await persons.GetSummariesAsync()).Where(x => x.FaceCount > 0).ToList();
        NamedCount = sums.Count(x => x.IsNamed).ToString("N0"); PeopleTotal = sums.Count.ToString("N0");
        Subtitle = withFaces == 0 ? "Tag a photo or scan your library to get started" : "Photos where faces were found";
        HeroLine = $"faces found · {PhotoCount} photos · {NamedCount} named";
        _ = FillThumbnailsAsync().ContinueWith(_ => MainThread.BeginInvokeOnMainThread(() =>
        {
            Cover1 = Items.ElementAtOrDefault(0)?.Thumbnail; Cover2 = Items.ElementAtOrDefault(1)?.Thumbnail; Cover3 = Items.ElementAtOrDefault(2)?.Thumbnail;
        }));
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
            var list = await photos.GetPhotosWithFacesAsync(PageSize, Items.Count, OnlyNeedingTags);
            _allLoaded = list.Count < PageSize;
            var resolution = await photos.GetResolutionAsync();
            foreach (var p in list) Items.Add(Make(p, resolution));
            _ = FillThumbnailsAsync();
        }
        finally { _loadingMore = false; IsLoadingMore = false; }
    }

    /// <summary>Thumbnails for items that don't have one yet (cached on disk; new ones are made one at a time).</summary>
    private async Task FillThumbnailsAsync()
    {
        _thumbCts?.Cancel();
        var cts = _thumbCts = new CancellationTokenSource();
        var n = 0;
        foreach (var item in Items.Where(i => i.Thumbnail == null).ToList())
        {
            if (cts.IsCancellationRequested) return;
            var path = await images.GetThumbnailPathAsync(item.PhotoId);
            if (path != null) item.Thumbnail = ImageSource.FromFile(path); else item.Failed = true;
            if (++n % 12 == 0) await Task.Yield();
        }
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
