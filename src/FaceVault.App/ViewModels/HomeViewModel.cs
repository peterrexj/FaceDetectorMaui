using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.Controls;
using FaceVault.App.Services;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

/// <summary>One thing waiting for the user ("Name 395 people"); Route is the screen it opens.</summary>
public sealed record NeedItem(string Glyph, string Title, string Detail, string Route);

/// <summary>A person on Home (favourite, or in the most-photographed list).</summary>
public sealed partial class HomePerson : ObservableObject
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public string CountText { get; init; } = "";
    public Guid? FaceId { get; init; }
    public int PhotoCount { get; init; }
    /// <summary>0..1 share of the most-photographed person, for the little bar.</summary>
    public double Share { get; init; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private ImageSource? thumbnail;
    public bool IsLoading => Thumbnail == null;
}

/// <summary>
/// Home: a glanceable summary and shortcuts. Every section is read cheaply and loads top-down; the page shows
/// placeholders until <see cref="HasLoaded"/>. Nothing here starts a scan or a duplicate search by itself.
/// </summary>
public sealed partial class HomeViewModel : BusyViewModel
{
    private readonly DashboardService _dashboard;
    private readonly PersonService _people;
    private readonly ScanCoordinator _scanner;
    private readonly QuickConfirmService _quick;
    private readonly MergeSuggestionService _merges;
    private readonly PhotoRepository _photos;
    private readonly PhotoImageService _images;
    private readonly IPhotoThumbnailStore _thumbs;
    private bool _dirty = true;

    public HomeViewModel(DashboardService dashboard, PersonService people, ScanCoordinator scanner, QuickConfirmService quick,
        MergeSuggestionService merges, PhotoRepository photos, PhotoImageService images, IPhotoThumbnailStore thumbs)
    {
        _dashboard = dashboard; _people = people; _scanner = scanner; _quick = quick; _merges = merges;
        _photos = photos; _images = images; _thumbs = thumbs;
        _people.PeopleChanged += () => _dirty = true;
        _scanner.ProgressChanged += _ => MainThread.BeginInvokeOnMainThread(UpdateScanPill);
        Greeting = GreetingFor(DateTime.Now);
    }

    public ObservableCollection<NeedItem> Needs { get; } = [];
    public ObservableCollection<HomePerson> Favorites { get; } = [];
    public ObservableCollection<HomePerson> TopPeople { get; } = [];
    public ObservableCollection<PhotoItem> Recent { get; } = [];

    [ObservableProperty] private string greeting = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowSkeleton))] private bool hasLoaded;
    public bool ShowSkeleton => !HasLoaded;
    [ObservableProperty] private bool isEmptyLibrary;

    [ObservableProperty] private string photosValue = "–", peopleValue = "–", facesValue = "–", namedValue = "–", namedDetail = "";
    [ObservableProperty] private string scanPillText = "";
    [ObservableProperty] private Color? scanPillColor;
    private static Color Theme(string key) => Application.Current!.Resources.TryGetValue(key, out var v) && v is Color c ? c : Colors.Gray;
    [ObservableProperty] private bool canScanNow;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowCaughtUp))] private bool hasNeeds;
    public bool ShowCaughtUp => HasLoaded && !HasNeeds && !IsEmptyLibrary;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowFavoritesEmpty))] private bool hasFavorites;
    public bool ShowFavoritesEmpty => HasLoaded && !HasFavorites && !IsEmptyLibrary;
    [ObservableProperty] private bool hasTopPeople;
    [ObservableProperty] private bool hasRecent;

    [ObservableProperty] private double namedProgress;
    [ObservableProperty] private string namedText = "";
    [ObservableProperty] private double storageProgress;
    [ObservableProperty] private string storageText = "";

    private static string GreetingFor(DateTime now) => now.Hour switch { < 5 => "Up late", < 12 => "Good morning", < 18 => "Good afternoon", _ => "Good evening" };

    /// <summary>Called from OnAppearing. Reloads when something changed (or on first visit); cheap enough to just do it.</summary>
    public Task LoadAsync() => RunHomeLoadAsync();

    private async Task RunHomeLoadAsync()
    {
        try
        {
            Greeting = GreetingFor(DateTime.Now);
            var snap = await _dashboard.GetAsync(PageToken);
            PageToken.ThrowIfCancellationRequested();
            Apply(snap);
            _dirty = false;
            UpdateScanPill();
            _ = FillAsync(snap);                              // pictures behind the boxes
            _ = LoadNeedsAsync(snap);                         // slower checks, one by one
            _ = RefreshStorageAsync();
        }
        catch (OperationCanceledException) { WasInterrupted = true; }
    }

    private void Apply(DashboardSnapshot s)
    {
        IsEmptyLibrary = s.People == 0 && s.PhotosWithFaces == 0;
        PhotosValue = s.PhotosWithFaces.ToString("N0"); PeopleValue = s.People.ToString("N0"); FacesValue = s.Faces.ToString("N0");
        NamedValue = $"{s.NamedPeople:N0} / {s.People:N0}";
        NamedDetail = s.UnnamedPeople == 0 ? "everyone named" : $"{s.UnnamedPeople:N0} to go";
        NamedProgress = s.NamedShare;
        NamedText = s.People == 0 ? "No people yet" : $"{s.NamedPeople:N0} of {s.People:N0} people named";

        var top = s.TopPeople.FirstOrDefault()?.PhotoCount ?? 1;
        Favorites.Clear(); foreach (var p in s.Favorites) Favorites.Add(Make(p, top));
        TopPeople.Clear(); foreach (var p in s.TopPeople) TopPeople.Add(Make(p, top));
        HasFavorites = Favorites.Count > 0; HasTopPeople = TopPeople.Count > 0;

        Recent.Clear();
        foreach (var id in s.RecentPhotoIds) Recent.Add(new PhotoItem { PhotoId = id });
        HasRecent = Recent.Count > 0;
        HasLoaded = true;
        OnPropertyChanged(nameof(ShowCaughtUp)); OnPropertyChanged(nameof(ShowFavoritesEmpty));
    }

    private static HomePerson Make(DashboardPerson p, int top) => new()
    {
        Id = p.Id, Title = p.Title, FaceId = p.FaceId, PhotoCount = p.PhotoCount,
        CountText = p.PhotoCount == 1 ? "1 photo" : $"{p.PhotoCount:N0} photos",
        Share = top <= 0 ? 0 : Math.Clamp((double)p.PhotoCount / top, 0.04, 1)
    };

    private async Task FillAsync(DashboardSnapshot snap)
    {
        var n = 0;
        foreach (var person in Favorites.Concat(TopPeople).ToList())
        {
            if (PageToken.IsCancellationRequested) { WasInterrupted = true; return; }
            try
            {
                var fid = person.FaceId;
                var path = fid is { } f ? await Task.Run(() => _thumbs.GetFaceThumbnailPath(f)) : null;
                if (path != null) person.Thumbnail = ImageSource.FromFile(path);
            }
            catch { }
            if (++n % 6 == 0) await Task.Yield();
        }
        foreach (var photo in Recent.ToList())
        {
            if (PageToken.IsCancellationRequested) { WasInterrupted = true; return; }
            try
            {
                var path = await _images.GetThumbnailPathAsync(photo.PhotoId);
                if (path != null) photo.Thumbnail = ImageSource.FromFile(path); else photo.Failed = true;
            }
            catch { photo.Failed = true; }
        }
    }

    /// <summary>"Needs you": the cheap items appear at once, the slower ones (matches, duplicates) are added as they're known.</summary>
    private async Task LoadNeedsAsync(DashboardSnapshot snap)
    {
        try
        {
            var items = new List<NeedItem>();
            if (snap.UnnamedPeople > 0)
                items.Add(new("✎", snap.UnnamedPeople == 1 ? "Name 1 person" : $"Name {snap.UnnamedPeople:N0} people", "Start with the most photographed", "naming"));
            if (snap.UngroupedFaces > 0)
                items.Add(new("◌", snap.UngroupedFaces == 1 ? "1 face isn't grouped yet" : $"{snap.UngroupedFaces:N0} faces aren't grouped yet", "Open them and sort them", "unsorted"));
            SetNeeds(items);

            var pending = await _quick.CountAsync();
            PageToken.ThrowIfCancellationRequested();
            if (pending > 0) items.Insert(0, new("✓", pending == 1 ? "1 likely match to confirm" : $"{pending:N0} likely matches to confirm", "Faces matched to people you named", "quickconfirm"));
            SetNeeds(items);

            if (snap.People >= 2)
            {
                if (await _merges.IsUpToDateAsync())
                {
                    var n = _merges.Latest.Count;
                    if (n > 0) items.Add(new("⧉", n == 1 ? "1 possible duplicate" : $"{n:N0} possible duplicates", "People who may be the same person", "merge"));
                }
                else items.Add(new("⧉", "Look for duplicates", "Not checked yet. Runs only when you ask.", "//People"));
                SetNeeds(items);
            }
        }
        catch (OperationCanceledException) { WasInterrupted = true; }
        catch { /* the rest of Home still works without these */ }
    }

    private void SetNeeds(List<NeedItem> items)
    {
        Needs.Clear(); foreach (var i in items) Needs.Add(i);
        HasNeeds = Needs.Count > 0;
        OnPropertyChanged(nameof(ShowCaughtUp));
    }

    private void UpdateScanPill()
    {
        var p = _scanner.Progress;
        if (_scanner.IsRunning)
        {
            var pct = p.PhotosTotal > 0 ? (int)Math.Min(100, 100.0 * p.PhotosProcessed / p.PhotosTotal) : 0;
            ScanPillText = p.State == ScanState.Paused ? $"Scan paused · {pct}%" : p.Phase != null ? "Scan finishing up…" : $"Scanning… {pct}%";
            ScanPillColor = Theme("FaceAppAccent"); CanScanNow = false;
        }
        else { _ = ShowIdleScanPillAsync(); }
    }

    private async Task ShowIdleScanPillAsync()
    {
        try
        {
            var waiting = await _photos.CountAsync(PhotoScanStatus.Pending) + await _photos.CountAsync(PhotoScanStatus.Stale);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_scanner.IsRunning) return;
                ScanPillText = waiting > 0 ? $"{waiting:N0} photos waiting to scan" : "✓ Scan up to date";
                ScanPillColor = Theme(waiting > 0 ? "FaceAppWarning" : "FaceAppSuccess");
                CanScanNow = waiting > 0;
            });
        }
        catch { }
    }

    private async Task RefreshStorageAsync()
    {
        try
        {
            var bytes = await Task.Run(() =>
                new[] { AppPaths.Database, AppPaths.Database + "-wal", AppPaths.Database + "-shm" }.Where(File.Exists).Sum(f => new FileInfo(f).Length)
                + StorageSize.DirSize(AppPaths.FaceThumbs) + StorageSize.DirSize(AppPaths.PhotoThumbs) + StorageSize.DirSize(AppPaths.Picked));
            StorageText = $"{StorageSize.FormatBytes(bytes)} used by FaceVault";
            StorageProgress = Math.Clamp(bytes / (512.0 * 1024 * 1024), 0.02, 1);   // bar is relative to 512 MB, just a rough sense of size
        }
        catch { }
    }

    // ---- actions -------------------------------------------------------------------------

    [RelayCommand] private Task OpenNeedAsync(NeedItem item) => Shell.Current.GoToAsync(item.Route);
    [RelayCommand] private Task OpenPersonAsync(HomePerson p) => Shell.Current.GoToAsync("person", new Dictionary<string, object> { ["personId"] = p.Id.ToString() });
    [RelayCommand] private Task OpenPhotoAsync(PhotoItem p) => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = p.PhotoId });
    [RelayCommand] private Task SeeAllPhotosAsync() => Shell.Current.GoToAsync("//Photos");
    [RelayCommand] private Task SeeAllPeopleAsync() => Shell.Current.GoToAsync("//People");
    [RelayCommand] private Task OpenScanAsync() => Shell.Current.GoToAsync("//Scan");

    /// <summary>"＋ Add": choose someone to star. Named people first, then the most photographed.</summary>
    [RelayCommand]
    private async Task AddFavoriteAsync()
    {
        var snap = await _dashboard.GetAsync();
        var current = snap.Favorites.Select(f => f.Id).ToHashSet();
        var candidates = snap.TopPeople.Concat(snap.Favorites).Where(p => !current.Contains(p.Id)).ToList();
        if (candidates.Count == 0) { await Shell.Current.AlertAsync("Favourites", "Open a person (People tab) and tap the ☆ to add them here.", "OK"); return; }
        var pick = await Shell.Current.SheetAsync("Add a favourite", "Cancel", null, candidates.Select(c => c.Title).ToArray());
        var chosen = candidates.FirstOrDefault(c => c.Title == pick);
        if (chosen == null) return;
        await _people.SetFavoriteAsync(chosen.Id, true);
        await LoadAsync();
    }
}
