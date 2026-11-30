using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;

namespace FaceVault.App.ViewModels;

public sealed class UnsortedFace
{
    public required string PhotoId { get; init; }
    public required Guid FaceId { get; init; }
    public ImageSource? Thumbnail { get; init; }
}

/// <summary>Faces the scan found but couldn't group with anyone (usually one-off appearances). Tap one to open its photo and name it.</summary>
public sealed partial class UnsortedFacesViewModel(FaceRepository faces, IPhotoThumbnailStore thumbs) : ObservableObject
{
    public ObservableCollection<UnsortedFace> Items { get; } = [];
    [ObservableProperty] private string subtitle = "";
    [ObservableProperty] private bool isEmpty = true;

    public async Task LoadAsync()
    {
        var total = await faces.CountUnassignedAsync();
        var list = await faces.GetUnassignedAsync();
        Items.Clear();
        foreach (var f in list)
        {
            var tp = thumbs.GetFaceThumbnailPath(f.Id);
            Items.Add(new UnsortedFace { PhotoId = f.PhotoId, FaceId = f.Id, Thumbnail = tp == null ? null : ImageSource.FromFile(tp) });
        }
        IsEmpty = Items.Count == 0;
        Subtitle = total == 0 ? "" : total > Items.Count ? $"{total:N0} faces · showing the clearest {Items.Count:N0}" : $"{total:N0} {(total == 1 ? "face" : "faces")} · tap one to open its photo and name it";
    }

    [RelayCommand]
    private Task OpenAsync(UnsortedFace item) => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = item.PhotoId, ["faceId"] = item.FaceId.ToString() });
}
