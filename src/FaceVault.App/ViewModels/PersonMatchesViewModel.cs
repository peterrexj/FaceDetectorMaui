using FaceVault.App.Controls;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

/// <summary>One face tile in the person workspace (a match to accept, or a face already confirmed).</summary>
public sealed partial class MatchFace : BusyViewModel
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
    PersonMatchService matches, PersonService people, PersonRepository persons, FaceRepository faces, IPhotoThumbnailStore thumbs) : BusyViewModel
{
    private static readonly int[] Levels = [80, 85, 90];
    private IReadOnlyList<PersonMatch> _found = [];
    private Func<Task>? _undo;
    private int _generation;

    public Guid PersonId { get; private set; }
    public ObservableCollection<MatchFace> Items { get; } = [];
    public ObservableCollection<MatchFace> PrimaryChoices { get; } = [];
    public IReadOnlyList<string> LevelLabels { get; } = Levels.Select(l => $"{l}%+").ToList();
    [ObservableProperty] private IReadOnlyList<string> tabLabels = ["To confirm", "Possible", "Confirmed", "Not them"];
    [ObservableProperty] private int tabIndex;
    [ObservableProperty] private int levelIndex;
    [ObservableProperty] private string title = "";
    [ObservableProperty] private string subtitle = "";
    [ObservableProperty] private string acceptText = "";
    [ObservableProperty] private string emptyText = "";
    [ObservableProperty] private string receiptText = "";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool hasReceipt;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowDecide), nameof(ShowSelectTools))] private bool showToConfirm = true;
    [ObservableProperty] private bool canAccept;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private bool hasPrimaryChoices;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowDecide), nameof(ShowSelectTools))] private bool showPossible;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowRestore), nameof(ShowSelectTools))] private bool showRejected;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowMove), nameof(ShowSelectTools))] private bool showConfirmed;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowDecide), nameof(ShowRestore), nameof(ShowMove))] private bool hasSelection;
    public bool ShowDecide => (ShowPossible || ShowToConfirm) && HasSelection;
    public bool ShowRestore => ShowRejected && HasSelection;
    public bool ShowMove => ShowConfirmed && HasSelection;
    public bool ShowSelectTools => ShowPossible || ShowRejected || ShowConfirmed || ShowToConfirm;
    private int _rejectedCount;
    [ObservableProperty] private string selectionText = "";
    [ObservableProperty] private string acceptSelectedText = "";
    [ObservableProperty] private string selectNearText = "";
    private int _selectNearPercent;

    private int MinPercent => Levels[Math.Clamp(LevelIndex, 0, Levels.Length - 1)];
    private int _confirmedCount;

    public Task LoadAsync(Guid personId) => RunAsync("Finding matches…", () => LoadCoreAsync(personId));

    private async Task LoadCoreAsync(Guid personId)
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
            if (PageToken.IsCancellationRequested) { WasInterrupted = true; return; }
            _confirmedCount = (await persons.GetLinksAsync(PersonId)).Count(l => l.IsConfirmed);
            _rejectedCount = (await matches.GetRejectedAsync(PersonId)).Count;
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
        ShowConfirmed = TabIndex == 2;
        ShowRejected = TabIndex == 3;
        var batch = new List<MatchFace>();
        if (ShowToConfirm)
        {
            var strong = Strong;
            batch = strong.Select(m => new MatchFace { FaceId = m.FaceId, PhotoId = m.PhotoId, Percent = m.Percent, CanSelect = true }).ToList();
            CanAccept = batch.Count > 0;
            AcceptText = batch.Count == 1 ? "Accept this face" : $"Accept all {batch.Count:N0}";
            var below = _found.Count - strong.Count;
            Subtitle = batch.Count == 0
                ? (below > 0 ? $"No match is {MinPercent}% or better. {below:N0} weaker {(below == 1 ? "face is" : "faces are")} still possible." : "")
                : $"{batch.Count:N0} {(batch.Count == 1 ? "face looks" : "faces look")} like {Title} at {MinPercent}% or better, from any group. Tap ↗ to see the photo, or tick one to accept/reject it by hand.";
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
        else if (ShowRejected)
        {
            batch = (await matches.GetRejectedAsync(PersonId)).Select(f => new MatchFace { FaceId = f.Id, PhotoId = f.PhotoId, CanSelect = true }).ToList();
            CanAccept = false;
            Subtitle = batch.Count == 0 ? "" : $"{batch.Count:N0} {(batch.Count == 1 ? "face" : "faces")} you marked as NOT {Title}. Wrong click? Tick them and choose Put back.";
            EmptyText = "Nothing here. Faces you mark “Not this person” are kept here so you can put them back.";
        }
        else
        {
            var links = (await persons.GetLinksAsync(PersonId)).Where(l => l.IsConfirmed).Select(l => l.FaceId).ToHashSet();
            var mine = (await faces.GetForPersonAsync(PersonId)).Where(f => links.Contains(f.Id)).ToList();
            batch = mine.Select(f => new MatchFace { FaceId = f.Id, PhotoId = f.PhotoId, CanSelect = true }).ToList();
            CanAccept = false;
            Subtitle = batch.Count == 0 ? "" : $"{batch.Count:N0} {(batch.Count == 1 ? "face" : "faces")} you've confirmed as {Title}. Spot a face that isn't them? Tick it and move it to the right person.";
            EmptyText = "Nothing confirmed yet. Accept matches on the “To confirm” tab.";
        }
        if (gen != _generation) return;
        Items.Clear();
        foreach (var b in batch) Items.Add(b);
        IsEmpty = Items.Count == 0;
        TabLabels = [$"To confirm ({Strong.Count:N0})", $"Possible ({Possible.Count:N0})", $"Confirmed ({_confirmedCount:N0})", $"Not them ({_rejectedCount:N0})"];
        UpdateSelection();
        _ = FillAsync(batch, gen);
    }

    private async Task FillAsync(List<MatchFace> batch, int gen)
    {
        var n = 0;
        foreach (var item in batch)
        {
            if (gen != _generation) return;
            try
            {
                var tp = await Task.Run(() => thumbs.GetFaceThumbnailPath(item.FaceId));
                if (tp == null) item.Failed = true; else item.Thumbnail = ImageSource.FromFile(tp);
            }
            catch { item.Failed = true; }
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
        var ok = await Shell.Current.AlertAsync("Not this person",
            $"Mark {sel.Count:N0} {(sel.Count == 1 ? "face" : "faces")} as NOT {Title}? They won't be suggested for them again.", "Mark", "Cancel");
        if (!ok) return;
        IsBusy = true;
        try
        {
            var receipt = await matches.RejectAsync(PersonId, sel.Select(s => s.FaceId));
            _undo = () => matches.UndoRejectAsync(receipt);
            ReceiptText = $"Marked {sel.Count:N0} {(sel.Count == 1 ? "face" : "faces")} as not {Title}.";
            HasReceipt = true; HasPrimaryChoices = false;
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    /// <summary>"Not them" tab: put wrongly rejected faces back in the running.</summary>
    [RelayCommand]
    private async Task RestoreSelectedAsync()
    {
        var sel = Selected;
        if (sel.Count == 0 || IsBusy) return;
        IsBusy = true;
        try
        {
            await matches.RestoreRejectedAsync(PersonId, sel.Select(s => s.FaceId));
            ReceiptText = $"Put back {sel.Count:N0} {(sel.Count == 1 ? "face" : "faces")}. They'll show up under To confirm or Possible if they look like {Title}.";
            HasReceipt = true; HasPrimaryChoices = false; _undo = null;
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    /// <summary>For faces the matcher can't link (e.g. a photo taken upside down): pick them yourself.</summary>
    [RelayCommand]
    private Task AddByHandAsync()
        => Shell.Current.GoToAsync("unsorted", new Dictionary<string, object> { ["personId"] = PersonId.ToString() });

    /// <summary>"Confirmed" tab: fix a wrongly grouped/merged face by moving it to a new or existing person — works any
    /// time, not just right after a merge.</summary>
    [RelayCommand]
    private async Task MoveSelectedAsync()
    {
        var sel = Selected;
        if (sel.Count == 0 || IsBusy) return;
        var choice = await Shell.Current.DisplayActionSheet($"Move {sel.Count} {(sel.Count == 1 ? "face" : "faces")} to…", "Cancel", null, "A new person", "An existing person…");
        if (choice is null or "Cancel") return;

        Guid? target = null; string? newName = null; string destinationTitle;
        if (choice == "A new person")
        {
            newName = await Shell.Current.DisplayPromptAsync("New person", "Name them now, or leave blank to name later.", "Create", "Cancel", placeholder: "Name");
            if (newName == null) return;
            destinationTitle = string.IsNullOrWhiteSpace(newName) ? "a new person" : newName.Trim();
        }
        else
        {
            var named = (await persons.GetSummariesAsync()).Where(p => p.IsNamed && p.Id != PersonId).OrderBy(p => p.DisplayName).ToList();
            if (named.Count == 0)
            {
                await Shell.Current.AlertAsync("No one to move to", "Name another person first, or move them to a new person instead.", "OK");
                return;
            }
            var pick = await Shell.Current.DisplayActionSheet("Move to…", "Cancel", null, named.Select(p => p.DisplayName!).ToArray());
            if (pick is null or "Cancel") return;
            var person = named.First(p => p.DisplayName == pick);
            target = person.Id; destinationTitle = person.DisplayName!;
        }

        IsBusy = true;
        try
        {
            var receipt = await people.SplitFacesAsync(PersonId, sel.Select(s => s.FaceId), target, newName);
            _undo = () => people.UndoSplitAsync(receipt);
            ReceiptText = $"Moved {sel.Count:N0} {(sel.Count == 1 ? "face" : "faces")} to {destinationTitle}.";
            HasReceipt = true; HasPrimaryChoices = false;
            await RefreshAsync();
        }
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
            var receipt = await matches.AcceptAsync(PersonId, toAccept);
            _undo = () => matches.UndoAsync(receipt);
            var n = receipt.FaceIds.Count;
            ReceiptText = $"Confirmed {n:N0} {(n == 1 ? "face" : "faces")} as {Title}.";
            HasReceipt = true;
            await LoadPrimaryChoicesAsync();
            await RefreshAsync();
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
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
        try
        {
            await people.SetPrimaryFaceAsync(PersonId, face.FaceId);
            HasPrimaryChoices = false;
            ReceiptText = $"{ReceiptText.TrimEnd()} Main picture updated.";
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
    }

    [RelayCommand] private void KeepPrimary() => HasPrimaryChoices = false;

    [RelayCommand]
    private async Task UndoAsync()
    {
        if (_undo is not { } undo || IsBusy) return;
        IsBusy = true;
        try
        {
            await undo();
            _undo = null; HasReceipt = false; HasPrimaryChoices = false;
            await RefreshAsync();
        }
        finally { IsBusy = false; }
    }

    [RelayCommand] private void DismissReceipt() { HasReceipt = false; HasPrimaryChoices = false; _undo = null; }

    [RelayCommand]
    private Task OpenAsync(MatchFace item)
        => Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = item.PhotoId, ["faceId"] = item.FaceId.ToString() });
}
