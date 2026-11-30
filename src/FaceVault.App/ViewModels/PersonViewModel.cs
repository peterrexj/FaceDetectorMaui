using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.Services;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class ReviewFaceItem : ObservableObject
{
    public required Guid FaceId { get; init; }
    public ImageSource? Thumbnail { get; init; }
}

/// <summary>One face linked to this person (all the faces merged into them).</summary>
public sealed class PersonFaceItem
{
    public required Guid FaceId { get; init; }
    public required string PhotoId { get; init; }
    public ImageSource? Thumbnail { get; init; }
    public bool Confirmed { get; init; }
    /// <summary>This is the face shown as their main picture.</summary>
    public bool IsPrimary { get; init; }
    public string Star => IsPrimary ? "★" : "☆";
}

public sealed partial class PersonViewModel(
    PersonRepository persons, PhotoRepository photos, FaceRepository faces, PersonService personService,
    PhotoImageService images, IPhotoThumbnailStore thumbs) : ObservableObject
{
    public ObservableCollection<PhotoItem> Photos { get; } = [];
    public ObservableCollection<ReviewFaceItem> Review { get; } = [];
    /// <summary>Every face stored for this person (shown when you tap the picture).</summary>
    public ObservableCollection<PersonFaceItem> AllFaces { get; } = [];
    [ObservableProperty] private bool showFaces;
    [ObservableProperty] private string facesTitle = "";

    /// <summary>The ☆ on a face: make it this person's main picture.</summary>
    [RelayCommand]
    private async Task SetPrimaryAsync(PersonFaceItem item)
    {
        await personService.SetPrimaryFaceAsync(PersonId, item.FaceId);
        await LoadAsync(PersonId);
    }

    [RelayCommand] private void ToggleFaces() => ShowFaces = !ShowFaces;

    [RelayCommand]
    private Task OpenFaceAsync(PersonFaceItem item)
        => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = item.PhotoId, ["faceId"] = item.FaceId.ToString() });
    [ObservableProperty] private string title = "";
    [ObservableProperty] private string nameText = "";
    [ObservableProperty] private string countText = "";
    [ObservableProperty] private string photoValue = "0";
    [ObservableProperty] private string faceValue = "0";
    [ObservableProperty] private string heroSub = "photos";
    [ObservableProperty] private ImageSource? avatar;
    [ObservableProperty] private bool hasReview;
    [ObservableProperty] private bool isNamed;
    public Guid PersonId { get; private set; }
    private CancellationTokenSource? _thumbCts;

    private async Task LoadThumbnailsAsync(CancellationToken ct)
    {
        var n = 0;
        foreach (var item in Photos.ToList())
        {
            if (ct.IsCancellationRequested) return;
            try
            {
                var path = await images.GetThumbnailPathAsync(item.PhotoId);
                if (path != null && !ct.IsCancellationRequested) item.Thumbnail = ImageSource.FromFile(path);
            }
            catch { }
            if (++n % 12 == 0) await Task.Delay(1);   // keep the UI responsive
        }
    }

    public async Task LoadAsync(Guid id)
    {
        PersonId = id;
        var p = await persons.GetAsync(id);
        if (p == null) { await Shell.Current.GoToAsync(".."); return; }
        IsNamed = p.IsNamed;
        Title = p.IsNamed ? p.DisplayName! : "Unnamed person";
        NameText = p.DisplayName ?? "";
        var tp = p.RepresentativeFaceId is { } fid ? thumbs.GetFaceThumbnailPath(fid) : null;
        Avatar = tp == null ? null : ImageSource.FromFile(tp);

        var list = await photos.GetPhotosForPersonAsync(id);
        CountText = list.Count == 1 ? "1 photo" : $"{list.Count} photos";
        PhotoValue = list.Count.ToString("N0");
        var personFaces = await faces.GetForPersonAsync(id);
        var confirmed = (await persons.GetLinksAsync(id)).Where(l => l.IsConfirmed).Select(l => l.FaceId).ToHashSet();
        var faceTotal = personFaces.Count;
        AllFaces.Clear();
        foreach (var f in personFaces.OrderByDescending(f => confirmed.Contains(f.Id)).ThenByDescending(f => f.QualityScore).Take(200))
        {
            var t = thumbs.GetFaceThumbnailPath(f.Id);
            AllFaces.Add(new PersonFaceItem { FaceId = f.Id, PhotoId = f.PhotoId, Thumbnail = t == null ? null : ImageSource.FromFile(t), Confirmed = confirmed.Contains(f.Id), IsPrimary = f.Id == p.RepresentativeFaceId });
        }
        FacesTitle = faceTotal == 1 ? "1 FACE STORED FOR THEM" : $"{faceTotal:N0} FACES STORED FOR THEM" + (faceTotal > 200 ? " (first 200 shown)" : "");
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
        await personService.RenameAsync(PersonId, NameText);
        await LoadAsync(PersonId);
    }

    [RelayCommand]
    private async Task NotThisPersonAsync(ReviewFaceItem item)
    {
        await personService.RejectFaceAsync(PersonId, item.FaceId);
        await LoadAsync(PersonId);
    }

    [RelayCommand]
    private async Task ConfirmFaceAsync(ReviewFaceItem item)
    {
        await personService.ConfirmFaceAsync(PersonId, item.FaceId);
        await LoadAsync(PersonId);
    }

    [RelayCommand]
    private Task OpenPhotoAsync(PhotoItem item)
        => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = item.PhotoId, ["viewOnly"] = "1" });

    [RelayCommand]
    private async Task DeleteAsync()
    {
        var ok = await Shell.Current.DisplayAlertAsync("Remove person",
            "This removes the person and their tags. Your photos are not touched.", "Remove", "Cancel");
        if (!ok) return;
        await personService.DeletePersonAsync(PersonId);
        await Shell.Current.GoToAsync("..");
    }
}
