using FaceVault.App.Controls;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.Services;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class ReviewFaceItem : BusyViewModel
{
    public required Guid FaceId { get; init; }
    public ImageSource? Thumbnail { get; init; }
}

public sealed partial class PersonViewModel(
    PersonRepository persons, PhotoRepository photos, FaceRepository faces, PersonService personService,
    PhotoImageService images, IPhotoThumbnailStore thumbs, PersonMatchService matches, FreeTierService gate) : BusyViewModel
{
    public ObservableCollection<PhotoItem> Photos { get; } = [];
    public ObservableCollection<ReviewFaceItem> Review { get; } = [];

    /// <summary>Opens the face workspace: new matches to confirm, plus (on the Confirmed tab) a way to move/split off
    /// faces that were wrongly grouped — works whether or not this person has a name yet.</summary>
    [RelayCommand]
    private Task OpenMatchesAsync()
        => Shell.Current.GoToAsync("matches", new Dictionary<string, object> { ["personId"] = PersonId.ToString() });

    [RelayCommand]
    private async Task StopTrackingAsync()
    {
        var ok = await Shell.Current.AlertAsync("Stop tracking",
            $"Hide {Title} from People and suggestions? New photos of them are quietly filed under them instead of appearing as new people. You can track them again from People › Stopped tracking.", "Stop tracking", "Cancel");
        if (!ok) return;
        try { await personService.SetIgnoredAsync([PersonId], true); }
        catch (PremiumRequiredException pre) { await Paywall.OpenAsync(pre.Feature); return; }
        await Shell.Current.GoToAsync("..");
    }

    [ObservableProperty] private string matchesText = "Find & confirm all their faces";
    [ObservableProperty] private string title = "";
    [ObservableProperty] private string nameText = "";
    [ObservableProperty] private string countText = "";
    [ObservableProperty] private string photoValue = "0";
    [ObservableProperty] private string faceValue = "0";
    [ObservableProperty] private string heroSub = "photos";
    [ObservableProperty] private ImageSource? avatar;
    [ObservableProperty] private bool hasReview;
    [ObservableProperty] private bool isNamed;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FavoriteText))] private bool isFavorite;
    public string FavoriteText => IsFavorite ? "★ In your favourites" : "☆ Add to favourites";

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        IsFavorite = !IsFavorite;
        await personService.SetFavoriteAsync(PersonId, IsFavorite);
    }
    public Guid PersonId { get; private set; }
    private CancellationTokenSource? _thumbCts;

    private async Task LoadThumbnailsAsync(CancellationToken ct)
    {
        var n = 0;
        foreach (var item in Photos.ToList())
        {
            if (ct.IsCancellationRequested) return;
            if (PageToken.IsCancellationRequested) { WasInterrupted = true; return; }
            try
            {
                var path = await images.GetThumbnailPathAsync(item.PhotoId);
                if (path != null && !ct.IsCancellationRequested) item.Thumbnail = ImageSource.FromFile(path);
            }
            catch { }
            if (++n % 12 == 0) await Task.Delay(1);   // keep the UI responsive
        }
    }

    public Task LoadAsync(Guid id) => RunAsync("Opening…", () => LoadCoreAsync(id));

    private async Task LoadCoreAsync(Guid id)
    {
        PersonId = id;
        var p = await persons.GetAsync(id);
        if (p == null) { await Shell.Current.GoToAsync(".."); return; }
        if (!await gate.IsUnlockedAsync(id)) { await Shell.Current.GoToAsync(".."); await Paywall.OpenAsync("Opening every person"); return; }
        IsNamed = p.IsNamed; IsFavorite = p.IsFavorite;
        Title = p.IsNamed ? p.DisplayName! : "Unnamed person";
        NameText = p.DisplayName ?? "";
        var tp = p.RepresentativeFaceId is { } fid ? thumbs.GetFaceThumbnailPath(fid) : null;
        Avatar = tp == null ? null : ImageSource.FromFile(tp);

        PageToken.ThrowIfCancellationRequested();
        var list = await photos.GetPhotosForPersonAsync(id);
        PageToken.ThrowIfCancellationRequested();
        CountText = list.Count == 1 ? "1 photo" : $"{list.Count} photos";
        PhotoValue = list.Count.ToString("N0");
        var personFaces = await faces.GetForPersonAsync(id);
        var confirmed = (await persons.GetLinksAsync(id)).Where(l => l.IsConfirmed).Select(l => l.FaceId).ToHashSet();
        var faceTotal = personFaces.Count;
        var facePerPhoto = personFaces.GroupBy(f => f.PhotoId).ToDictionary(g => g.Key, g => g.OrderByDescending(f => confirmed.Contains(f.Id)).First().Id);
        FaceValue = faceTotal.ToString("N0");
        HeroSub = (list.Count == 1 ? "photo" : "photos") + $" · {faceTotal:N0} {(faceTotal == 1 ? "face" : "faces")}";
        _thumbCts?.Cancel();
        var cts = _thumbCts = new CancellationTokenSource();
        Photos.Clear();
        foreach (var ph in list) Photos.Add(new PhotoItem
        {
            PhotoId = ph.Id, FaceCount = ph.FaceCount,
            PersonFace = facePerPhoto.TryGetValue(ph.Id, out var pf) && thumbs.GetFaceThumbnailPath(pf) is { } tp2 ? ImageSource.FromFile(tp2) : null
        });
        _ = LoadThumbnailsAsync(cts.Token);   // thousands of photos: fill thumbnails in the background, top of the grid first
        await LoadReviewAsync();
        _ = LoadWaitingAsync(id);
    }

    /// <summary>Count of strong matches waiting for this person (new scans add to it), shown on the button.</summary>
    private async Task LoadWaitingAsync(Guid id)
    {
        try
        {
            var n = (await matches.FindAsync(id, PersonMatchService.StrongPercent)).Count;
            if (id == PersonId) MatchesText = n == 0 ? "Find & confirm all their faces" : $"Find & confirm all their faces ({n:N0} waiting)";
        }
        catch { }
    }

    private async Task LoadReviewAsync()
    {
        Review.Clear();
        foreach (var f in await personService.GetFacesToReviewAsync(PersonId, 10))
        {
            var t = thumbs.GetFaceThumbnailPath(f.Id);
            if (t != null) Review.Add(new ReviewFaceItem { FaceId = f.Id, Thumbnail = ImageSource.FromFile(t) });
        }
        HasReview = Review.Count > 1;
    }

    [RelayCommand]
    private async Task SaveNameAsync()
    {
        try
        {
            await personService.RenameAsync(PersonId, NameText);
            await LoadAsync(PersonId);
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
    }

    [RelayCommand]
    private async Task NotThisPersonAsync(ReviewFaceItem item)
    {
        try
        {
            await personService.RejectFaceAsync(PersonId, item.FaceId);
            await LoadAsync(PersonId);
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
    }

    [RelayCommand]
    private async Task ConfirmFaceAsync(ReviewFaceItem item)
    {
        try
        {
            await personService.ConfirmFaceAsync(PersonId, item.FaceId);
            await LoadAsync(PersonId);
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
    }

    [RelayCommand]
    private Task OpenPhotoAsync(PhotoItem item)
        => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = item.PhotoId, ["viewOnly"] = "1" });

    [RelayCommand]
    private async Task DeleteAsync()
    {
        var ok = await Shell.Current.AlertAsync("Remove person",
            $"Remove {Title}? They'll be kept in “Recently removed” for {PersonService.TrashRetentionDays} days in case you change your mind. Your photos are never touched.", "Remove", "Cancel");
        if (!ok) return;
        try
        {
            await personService.DeletePersonAsync(PersonId);
            await Shell.Current.GoToAsync("..");
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
    }
}
