using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

/// <summary>One face tile in the person workspace (a match to accept, or a face already confirmed).</summary>
public sealed partial class MatchFace : ObservableObject
{
    public required Guid FaceId { get; init; }
    public required string PhotoId { get; init; }
    public int Percent { get; init; }
    public string PercentText => Percent > 0 ? $"{Percent}%" : "";
    public bool HasPercent => Percent > 0;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private ImageSource? thumbnail;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private bool failed;
    public bool IsLoading => Thumbnail == null && !Failed;
    /// <summary>Possible-matches tab: ticked by the user for "Accept selected" / "Not this person".</summary>
    [ObservableProperty] private bool isSelected;
    public bool CanSelect { get; init; }
}

/// <summary>
/// The person workspace: every face that matches ONE person, whichever group it sits in. "To confirm" shows the strong matches
/// with a one-tap Accept all; "Possible" lists weaker matches for a manual check (no accept-all: it may be someone else);
/// "Confirmed" shows what is already settled.
/// </summary>
public sealed partial class PersonMatchesViewModel(
    PersonMatchService matches, PersonService people, PersonRepository persons, FaceRepository faces, IPhotoThumbnailStore thumbs) : ObservableObject
{
    private static readonly int[] Levels = [80, 85, 90];
    private IReadOnlyList<PersonMatch> _found = [];
    private AcceptReceipt? _receipt;
    private int _generation;

    public Guid PersonId { get; private set; }
    public ObservableCollection<MatchFace> Items { get; } = [];
    public ObservableCollection<MatchFace> PrimaryChoices { get; } = [];
    public IReadOnlyList<string> LevelLabels { get; } = Levels.Select(l => $"{l}%+").ToList();
    [ObservableProperty] private IReadOnlyList<string> tabLabels = ["To confirm", "Possible", "Confirmed"];
    [ObservableProperty] private int tabIndex;
    [ObservableProperty] private int levelIndex;
    [ObservableProperty] private string title = "";
    [ObservableProperty] private string subtitle = "";
    [ObservableProperty] private string acceptText = "";
    [ObservableProperty] private string emptyText = "";
    [ObservableProperty] private string receiptText = "";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool hasReceipt;
    [ObservableProperty] private bool showToConfirm = true;
    [ObservableProperty] private bool canAccept;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private bool hasPrimaryChoices;

    [ObservableProperty] private bool showPossible;
    [ObservableProperty] private bool hasSelection;
    [ObservableProperty] private string selectionText = "";
    [ObservableProperty] private string acceptSelectedText = "";
    [ObservableProperty] private string selectNearText = "";
    private int _selectNearPercent;

    private int MinPercent => Levels[Math.Clamp(LevelIndex, 0, Levels.Length - 1)];
    private int _confirmedCount;

    public async Task LoadAsync(Guid personId)
    {
        PersonId = personId;
        var p = await persons.GetAsync(personId);
        if (p == null) { await Shell.Current.GoToAsync(".."); return; }
        Title = p.IsNamed ? p.DisplayName! : "Unnamed person";
        await RefreshAsync();
    }

    /// <summary>Re-run the search (after a scan, an accept, an undo…) and redraw the current tab.</summary>
    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            _found = await matches.FindAsync(PersonId, PersonMatchService.MinPercent);
            _confirmedCount = (await persons.GetLinksAsync(PersonId)).Count(l => l.IsConfirmed);
            await ShowTabAsync();
        }
        finally { IsBusy = false; }
    }

    partial void OnTabIndexChanged(int value) { if (PersonId != Guid.Empty) _ = ShowTabAsync(); }
    partial void OnLevelIndexChanged(int value) { if (PersonId != Guid.Empty) _ = ShowTabAsync(); }

    private IReadOnlyList<PersonMatch> Strong => _found.Where(m => m.Percent >= MinPercent).ToList();
    private IReadOnlyList<PersonMatch> Possible => _found.Where(m => m.Percent < MinPercent).ToList();

    private async Task ShowTabAsync()
    {
        var gen = ++_generation;
        ShowToConfirm = TabIndex == 0;
        ShowPossible = TabIndex == 1;
        var batch = new List<MatchFace>();
        if (ShowToConfirm)
        {
            var strong = Strong;
            batch = strong.Select(m => new MatchFace { FaceId = m.FaceId, PhotoId = m.PhotoId, Percent = m.Percent }).ToList();
            CanAccept = batch.Count > 0;
            AcceptText = batch.Count == 1 ? "Accept this face" : $"Accept all {batch.Count:N0}";
            var below = _found.Count - strong.Count;
            Subtitle = batch.Count == 0
                ? (below > 0 ? $"No match is {MinPercent}% or better. {below:N0} weaker {(below == 1 ? "face is" : "faces are")} still possible." : "")
                : $"{batch.Count:N0} {(batch.Count == 1 ? "face looks" : "faces look")} like {Title} at {MinPercent}% or better, from any group. Tap one to see its photo.";
            EmptyText = _found.Count == 0 ? "Nothing waiting. New matches show up here after each scan." : "No faces at this level. Try a lower percentage.";
        }
        else if (ShowPossible)
        {
            var maybe = Possible;
            batch = maybe.Select(m => new MatchFace { FaceId = m.FaceId, PhotoId = m.PhotoId, Percent = m.Percent, CanSelect = true }).ToList();
            CanAccept = false;
            _selectNearPercent = Math.Max(PersonMatchService.MinPercent, MinPercent - 10);
            SelectNearText = $"Select {_selectNearPercent}%+";
            Subtitle = batch.Count == 0 ? "" : $"{batch.Count:N0} weaker {(batch.Count == 1 ? "match" : "matches")} (below {MinPercent}%). These may be someone else, so tick the ones that are {Title}. Tap ↗ to see the photo.";
            EmptyText = "No weaker matches to check.";
        }
        else
        {
            var links = (await persons.GetLinksAsync(PersonId)).Where(l => l.IsConfirmed).Select(l => l.FaceId).ToHashSet();
            var mine = (await faces.GetForPersonAsync(PersonId)).Where(f => links.Contains(f.Id)).ToList();
            batch = mine.Select(f => new MatchFace { FaceId = f.Id, PhotoId = f.PhotoId }).ToList();
            CanAccept = false;
            Subtitle = batch.Count == 0 ? "" : $"{batch.Count:N0} {(batch.Count == 1 ? "face" : "faces")} you've confirmed as {Title}.";
            EmptyText = "Nothing confirmed yet. Accept matches on the “To confirm” tab.";
        }
        if (gen != _generation) return;
        Items.Clear();
        foreach (var b in batch) Items.Add(b);
        IsEmpty = Items.Count == 0;
        TabLabels = [$"To confirm ({Strong.Count:N0})", $"Possible ({Possible.Count:N0})", $"Confirmed ({_confirmedCount:N0})"];
        UpdateSelection();
        _ = FillAsync(batch, gen);
    }

    private async Task FillAsync(List<MatchFace> batch, int gen)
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

    // ---- possible matches: manual selection ------------------------------------------------------

    private List<MatchFace> Selected => Items.Where(i => i.IsSelected).ToList();

    private void UpdateSelection()
    {
        var n = Selected.Count;
        HasSelection = n > 0;
        SelectionText = n == 0 ? "Tap faces to select them" : $"{n:N0} selected";
        AcceptSelectedText = $"It's {Title} ({n:N0})";
    }

    /// <summary>Tap: tick/untick on the Possible tab, otherwise open the photo.</summary>
    [RelayCommand]
    private async Task TapAsync(MatchFace item)
    {
        if (!item.CanSelect) { await OpenAsync(item); return; }
        item.IsSelected = !item.IsSelected;
        UpdateSelection();
    }

    [RelayCommand] private void SelectAll() { foreach (var i in Items) i.IsSelected = true; UpdateSelection(); }
    [RelayCommand] private void SelectNear() { foreach (var i in Items) i.IsSelected = i.Percent >= _selectNearPercent; UpdateSelection(); }
    [RelayCommand] private void ClearSelection() { foreach (var i in Items) i.IsSelected = false; UpdateSelection(); }

    [RelayCommand]
    private Task AcceptSelectedAsync() => AcceptAsync(MatchesFor(Selected));

    [RelayCommand]
    private async Task RejectSelectedAsync()
    {
        var sel = Selected;
        if (sel.Count == 0 || IsBusy) return;
        var ok = await Shell.Current.DisplayAlertAsync("Not this person",
            $"Mark {sel.Count:N0} {(sel.Count == 1 ? "face" : "faces")} as NOT {Title}? They won't be suggested for them again.", "Mark", "Cancel");
        if (!ok) return;
        IsBusy = true;
        try { await matches.RejectAsync(PersonId, sel.Select(s => s.FaceId)); await RefreshAsync(); }
        finally { IsBusy = false; }
    }

    private IReadOnlyList<PersonMatch> MatchesFor(IEnumerable<MatchFace> faceItems)
    {
        var ids = faceItems.Select(f => f.FaceId).ToHashSet();
        return _found.Where(m => ids.Contains(m.FaceId)).ToList();
    }

    [RelayCommand]
    private Task AcceptAllAsync() => AcceptAsync(Strong);

    private async Task AcceptAsync(IReadOnlyList<PersonMatch> toAccept)
    {
        if (toAccept.Count == 0 || IsBusy) return;
        IsBusy = true;
        try
        {
            _receipt = await matches.AcceptAsync(PersonId, toAccept);
            var n = _receipt.FaceIds.Count;
            ReceiptText = $"Confirmed {n:N0} {(n == 1 ? "face" : "faces")} as {Title}.";
            HasReceipt = true;
            await LoadPrimaryChoicesAsync();
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    /// <summary>After a bulk accept: offer their sharpest confirmed faces as the main picture.</summary>
    private async Task LoadPrimaryChoicesAsync()
    {
        PrimaryChoices.Clear();
        var links = (await persons.GetLinksAsync(PersonId)).Where(l => l.IsConfirmed).Select(l => l.FaceId).ToHashSet();
        foreach (var f in (await faces.GetForPersonAsync(PersonId)).Where(f => links.Contains(f.Id)).Take(8))   // already best quality first
        {
            var tp = await Task.Run(() => thumbs.GetFaceThumbnailPath(f.Id));
            if (tp != null) PrimaryChoices.Add(new MatchFace { FaceId = f.Id, PhotoId = f.PhotoId, Thumbnail = ImageSource.FromFile(tp) });
        }
        HasPrimaryChoices = PrimaryChoices.Count > 1;
    }

    [RelayCommand]
    private async Task PickPrimaryAsync(MatchFace face)
    {
        await people.SetPrimaryFaceAsync(PersonId, face.FaceId);
        HasPrimaryChoices = false;
        ReceiptText = $"{ReceiptText.TrimEnd()} Main picture updated.";
    }

    [RelayCommand] private void KeepPrimary() => HasPrimaryChoices = false;

    [RelayCommand]
    private async Task UndoAsync()
    {
        if (_receipt is not { } r || IsBusy) return;
        IsBusy = true;
        try
        {
            await matches.UndoAsync(r);
            _receipt = null; HasReceipt = false; HasPrimaryChoices = false;
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    [RelayCommand] private void DismissReceipt() { HasReceipt = false; HasPrimaryChoices = false; _receipt = null; }

    [RelayCommand]
    private Task OpenAsync(MatchFace item)
        => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = item.PhotoId, ["faceId"] = item.FaceId.ToString() });
}
