using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;

namespace FaceVault.App.ViewModels;

public sealed partial class UnsortedFace : ObservableObject
{
    public required string PhotoId { get; init; }
    public required Guid FaceId { get; init; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private ImageSource? thumbnail;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private bool failed;
    public bool IsLoading => Thumbnail == null && !Failed;
}

/// <summary>Faces the scan found but couldn't group with anyone (usually one-off appearances). Tap one to open its photo and name it. Paged: boxes appear straight away, pictures fill in as they load.</summary>
public sealed partial class UnsortedFacesViewModel(FaceRepository faces, IPhotoThumbnailStore thumbs) : ObservableObject
{
    private const int PageSize = 60;
    private bool _allLoaded, _loadingMore;
    private int _total;
    private int _generation;

    public ObservableCollection<UnsortedFace> Items { get; } = [];
    [ObservableProperty] private string subtitle = "";
    [ObservableProperty] private bool isEmpty = true;
    [ObservableProperty] private bool isLoadingMore;

    public async Task LoadAsync()
    {
        var gen = ++_generation;
        _allLoaded = false; _loadingMore = false;
        _total = await faces.CountUnassignedAsync();
        Items.Clear();
        await LoadMoreAsync();
        if (gen == _generation) IsEmpty = Items.Count == 0;
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_allLoaded || _loadingMore) return;
        _loadingMore = true; IsLoadingMore = true;
        var gen = _generation;
        try
        {
            var list = await faces.GetUnassignedAsync(PageSize, Items.Count);
            if (gen != _generation) return;
            _allLoaded = list.Count < PageSize;
            var added = list.Select(f => new UnsortedFace { PhotoId = f.PhotoId, FaceId = f.Id }).ToList();
            foreach (var a in added) Items.Add(a);
            UpdateSubtitle();
            _ = FillAsync(added, gen);   // pictures arrive after the boxes are on screen
        }
        finally { _loadingMore = false; IsLoadingMore = false; }
    }

    private async Task FillAsync(List<UnsortedFace> batch, int gen)
    {
        var n = 0;
        foreach (var item in batch)
        {
            if (gen != _generation) return;
            var tp = await Task.Run(() => thumbs.GetFaceThumbnailPath(item.FaceId));
            if (tp == null) item.Failed = true; else item.Thumbnail = ImageSource.FromFile(tp);
            if (++n % 8 == 0) await Task.Yield();
        }
    }

    private void UpdateSubtitle() =>
        Subtitle = _total == 0 ? "" : $"{_total:N0} {(_total == 1 ? "face" : "faces")} · tap one to open its photo and name it";

    [RelayCommand]
    private Task OpenAsync(UnsortedFace item) => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = item.PhotoId, ["faceId"] = item.FaceId.ToString() });
}
