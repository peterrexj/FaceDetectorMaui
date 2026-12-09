using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class UnsortedFace : BusyViewModel
{
    public required string PhotoId { get; init; }
    public required Guid FaceId { get; init; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private ImageSource? thumbnail;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private bool failed;
    public bool IsLoading => Thumbnail == null && !Failed;
    [ObservableProperty] private bool isSelected;
}

/// <summary>Faces the scan found but couldn't group with anyone (usually one-off appearances). Tap one to open its photo and name it. Paged: boxes appear straight away, pictures fill in as they load.</summary>
public sealed partial class UnsortedFacesViewModel(FaceRepository faces, IPhotoThumbnailStore thumbs, PersonRepository persons, PersonMatchService matches) : BusyViewModel
{
    private const int PageSize = 60;
    private bool _allLoaded, _loadingMore;
    private int _total;
    private int _generation;

    public ObservableCollection<UnsortedFace> Items { get; } = [];
    [ObservableProperty] private string subtitle = "";
    [ObservableProperty] private bool isEmpty = true;
    [ObservableProperty] private bool isLoadingMore;

    // Pick mode (opened from a person's workspace): tick faces the matcher missed and add them to that person.
    private Guid? _personId;
    private string _personName = "";
    private Func<Task>? _undo;
    [ObservableProperty] private bool isPicking;
    [ObservableProperty] private bool hasSelection;
    [ObservableProperty] private string addText = "";
    [ObservableProperty] private bool hasReceipt;
    [ObservableProperty] private string receiptText = "";

    private Guid? _lastPerson;
    public Task LoadAsync(Guid? personId = null) { _lastPerson = personId; return RunAsync(null, () => LoadCoreAsync(personId)); }
    public Task ReloadAsync() => LoadAsync(_lastPerson);

    private async Task LoadCoreAsync(Guid? personId)
    {
        _personId = personId;
        IsPicking = personId != null;
        if (personId is { } pid) _personName = (await persons.GetAsync(pid))?.DisplayName ?? "this person";
        var gen = ++_generation;
        _allLoaded = false; _loadingMore = false;
        // phase 1: just the count, so the user sees "N faces" straight away
        Subtitle = "Counting faces…";
        _total = await faces.CountUnassignedAsync();
        PageToken.ThrowIfCancellationRequested();
        Items.Clear();
        UpdateSubtitle();
        IsEmpty = _total == 0;
        // phase 2: the first page of boxes, then their pictures
        await LoadMoreAsync();
        PageToken.ThrowIfCancellationRequested();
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
            if (PageToken.IsCancellationRequested) { WasInterrupted = true; return; }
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
            if (PageToken.IsCancellationRequested) { WasInterrupted = true; return; }
            try
            {
                var tp = await Task.Run(() => thumbs.GetFaceThumbnailPath(item.FaceId));
                if (tp == null) item.Failed = true; else item.Thumbnail = ImageSource.FromFile(tp);
            }
            catch { item.Failed = true; }
            if (++n % 8 == 0) await Task.Yield();
        }
    }

    private void UpdateSubtitle() =>
        Subtitle = _total == 0 ? ""
            : IsPicking ? $"{_total:N0} {(_total == 1 ? "face" : "faces")} not in any group · tick the ones that are {_personName}. Tap ↗ to see the photo."
            : $"{_total:N0} {(_total == 1 ? "face" : "faces")} · tap one to open its photo and name it";

    private List<UnsortedFace> Selected => Items.Where(i => i.IsSelected).ToList();

    private void UpdateSelection()
    {
        var n = Selected.Count;
        HasSelection = n > 0;
        AddText = $"Add {n:N0} to {_personName}";
    }

    /// <summary>Tap: tick/untick while picking, otherwise open the photo.</summary>
    [RelayCommand]
    private async Task TapAsync(UnsortedFace item)
    {
        if (!IsPicking) { await OpenAsync(item); return; }
        item.IsSelected = !item.IsSelected;
        UpdateSelection();
    }

    [RelayCommand]
    private async Task AddSelectedAsync()
    {
        var sel = Selected;
        if (_personId is not { } pid || sel.Count == 0) return;
        AcceptReceipt receipt;
        try { receipt = await matches.AddByHandAsync(pid, sel.Select(s => (s.FaceId, s.PhotoId))); }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); return; }
        _undo = () => matches.UndoAsync(receipt);
        ReceiptText = $"Added {receipt.FaceIds.Count:N0} {(receipt.FaceIds.Count == 1 ? "face" : "faces")} to {_personName}.";
        HasReceipt = true;
        await LoadAsync(pid);
        UpdateSelection();
    }

    [RelayCommand]
    private async Task UndoAsync()
    {
        if (_undo is not { } undo) return;
        await undo();
        _undo = null; HasReceipt = false;
        await LoadAsync(_personId);
        UpdateSelection();
    }

    [RelayCommand]
    private Task OpenAsync(UnsortedFace item) => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = item.PhotoId, ["faceId"] = item.FaceId.ToString() });
}
