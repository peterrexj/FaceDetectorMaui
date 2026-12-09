using FaceVault.App.Controls;
using FaceVault.App.Services;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class PersonItem : BusyViewModel
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public bool IsNamed { get; init; }
    public string CountText { get; init; } = "";
    public Guid? FaceId { get; init; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private ImageSource? thumbnail;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private bool failed;
    public bool IsLoading => Thumbnail == null && !Failed;
    [ObservableProperty] private bool isChecked;
    [ObservableProperty] private bool isFavorite;
    public bool IsLocked { get; init; }
}

public sealed partial class PeopleViewModel(
    PersonRepository persons, PersonService personService, IPhotoThumbnailStore thumbs, MergeSuggestionService merges, FaceRepository faces, QuickConfirmService quick, FreeTierService gate) : BusyViewModel
{
    private IReadOnlySet<Guid>? _unlocked;
    private bool _gateHooked;
    [ObservableProperty] private bool hasLockedBanner;
    [ObservableProperty] private string lockedBannerText = "";
    [RelayCommand] private Task UnlockAsync() => Paywall.OpenAsync();
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowNextSteps))] private bool hasQuickConfirm;
    [ObservableProperty] private string quickConfirmTitle = "";
    [RelayCommand] private Task QuickConfirmAsync() => Shell.Current.GoToAsync("quickconfirm");
    private CancellationTokenSource? _checkCts;
    private const int PageSize = 48;
    private List<PersonSummary> _all = [];
    private bool _loadingMore;
    private int _generation;
    public ObservableCollection<PersonItem> People { get; } = [];
    [ObservableProperty] private bool isLoadingMore;
    [ObservableProperty] private bool isEmpty = true;
    [ObservableProperty] private bool mergeMode;
    [ObservableProperty] private string subtitle = "";
    [ObservableProperty] private string mergeHint = "Select people to merge or stop tracking";
    [ObservableProperty] private bool hasIgnored;
    [ObservableProperty] private string ignoredText = "";
    [ObservableProperty] private bool hasDeleted;
    [ObservableProperty] private string deletedText = "";
    [ObservableProperty] private bool hasReceipt;
    [ObservableProperty] private string receiptText = "";
    private Func<Task>? _undo;

    // "Found x" banner: shown while checking (with x/y progress) and when matches were found.
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowBanner), nameof(ShowNextSteps), nameof(ShowCheckButton))] private bool isChecking;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowBanner), nameof(ShowNextSteps))] private bool hasSuggestions;
    [ObservableProperty] private double checkProgress;
    [ObservableProperty] private string bannerTitle = "";
    [ObservableProperty] private string bannerDetail = "";
    [ObservableProperty] private string peopleCount = "0";
    [ObservableProperty] private string namedCount = "0";
    [ObservableProperty] private string toNameCount = "0";
    [ObservableProperty] private string unnamedCount = "0";
    [ObservableProperty] private IReadOnlyList<ImageSource> avatarSources = [];
    [ObservableProperty] private int peopleTotalInt;
    [ObservableProperty] private string ungroupedCount = "0";
    [ObservableProperty] private bool hasToName;
    [ObservableProperty] private string toNameTitle = "";
    [ObservableProperty] private string toNameDetail = "";
    [ObservableProperty] private bool hasUngrouped;
    [ObservableProperty] private string ungroupedText = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowBanner), nameof(ShowNextSteps))] private bool canCheckDuplicates;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CheckButtonText))] private bool hasChecked;
    public string CheckButtonText => HasChecked ? "Check again" : "Check now";
    public bool ShowBanner => (IsChecking || HasSuggestions || CanCheckDuplicates) && !MergeMode;
    public bool ShowCheckButton => !IsChecking;
    public bool ShowNextSteps => (HasToName || ShowBanner || HasQuickConfirm) && !MergeMode;
    partial void OnMergeModeChanged(bool value) { OnPropertyChanged(nameof(ShowBanner)); OnPropertyChanged(nameof(ShowNextSteps)); }
    partial void OnHasToNameChanged(bool value) => OnPropertyChanged(nameof(ShowNextSteps));

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(EmptyTitle))] [NotifyPropertyChangedFor(nameof(EmptyDetail))] [NotifyPropertyChangedFor(nameof(IsLoadingFirst))] private bool hasLoaded;
    public bool IsLoadingFirst => !HasLoaded;
    public string EmptyTitle => HasLoaded ? "No people yet" : "Loading people…";
    public string EmptyDetail => HasLoaded ? "Tag faces in a photo, or run a scan to group the people in your library." : "Just a moment while your library opens.";

    public Task LoadAsync() => RunAsync(HasLoaded ? null : "Loading people…", LoadCoreAsync);

    private async Task LoadCoreAsync()
    {
        if (!_gateHooked) { _gateHooked = true; gate.Changed += () => _loadedStamp = null; }   // unlocking must rebuild the list
        var stamp = await persons.GetChangeStampAsync();
        await personService.PurgeOldDeletedAsync();
        var gen = ++_generation;
        gate.Invalidate();
        _all = (await persons.GetSummariesAsync()).Where(x => x.FaceCount > 0).ToList();
        _unlocked = await gate.UnlockedPeopleAsync();
        // Free version: the people with the most photos first, the rest blurred behind them.
        if (_unlocked != null) _all = _all.OrderByDescending(x => _unlocked.Contains(x.Id)).ThenByDescending(x => x.PhotoCount).ToList();
        var lockedCount = _unlocked == null ? 0 : _all.Count(x => !_unlocked.Contains(x.Id));
        HasLockedBanner = lockedCount > 0;
        LockedBannerText = lockedCount == 1 ? $"1 more person is locked. Unlock FaceVault to open everyone." : $"{lockedCount:N0} more people are locked. Unlock FaceVault to open everyone.";
        PageToken.ThrowIfCancellationRequested();
        // phase 1: the count and the stats appear first…
        PeopleTotalInt = _all.Count; PeopleCount = _all.Count.ToString("N0");
        People.Clear(); _loadingMore = false;
        // phase 2: …then the cards (boxes at once, pictures behind them)
        await LoadMoreAsync();
        PageToken.ThrowIfCancellationRequested();
        await RefreshStatsAsync();
        PageToken.ThrowIfCancellationRequested();
        _loadedStamp = stamp;
    }

    private string? _loadedStamp;

    /// <summary>Coming back to the page: only rebuild the list if people actually changed since it was built.</summary>
    public async Task LoadIfChangedAsync()
    {
        if (HasLoaded && _loadedStamp != null && _loadedStamp == await persons.GetChangeStampAsync()) { await ShowCachedDuplicatesAsync(); return; }
        await LoadAsync();
    }

    /// <summary>Leaving the page: stop the background duplicate search (it resumes/skips itself next visit).</summary>
    public void CancelBackgroundWork() { _checkCts?.Cancel(); if (IsChecking) { IsChecking = false; BannerTitle = "Look for duplicates"; BannerDetail = "The last check was interrupted. Run it again any time."; } }

    /// <summary>Take people off the screen right away (no full reload), then refresh just the counts.</summary>
    private async Task RemoveLocallyAsync(IEnumerable<Guid> ids)
    {
        var set = ids.ToHashSet();
        foreach (var x in People.Where(p => set.Contains(p.Id)).ToList()) People.Remove(x);
        _all = _all.Where(x => !set.Contains(x.Id)).ToList();
        await RefreshStatsAsync();
        _loadedStamp = await persons.GetChangeStampAsync();
    }

    private async Task RefreshStatsAsync()
    {
        var unnamed = _all.Count(x => !x.IsNamed);
        var ungrouped = await faces.CountUnassignedAsync();
        HasUngrouped = ungrouped > 0;
        var ignoredCount = (await persons.GetSummariesAsync(ignored: true)).Count(x => x.FaceCount > 0);
        HasIgnored = ignoredCount > 0;
        IgnoredText = $"Stopped tracking ({ignoredCount:N0})";
        var deletedCount = (await persons.GetDeletedSummariesAsync()).Count;
        HasDeleted = deletedCount > 0;
        DeletedText = $"Recently removed ({deletedCount:N0})";
        PeopleTotalInt = _all.Count;
        PeopleCount = _all.Count.ToString("N0"); NamedCount = (_all.Count - unnamed).ToString("N0"); ToNameCount = (unnamed + ungrouped).ToString("N0"); UnnamedCount = unnamed.ToString("N0"); UngroupedCount = ungrouped.ToString("N0");
        HasToName = unnamed > 0 || ungrouped > 0;
        var pending = await quick.CountAsync();
        HasQuickConfirm = pending > 0;
        QuickConfirmTitle = pending == 1 ? "1 likely match to confirm" : $"{pending:N0} likely matches to confirm";
        ToNameTitle = unnamed > 0 && ungrouped > 0 ? $"{unnamed} unnamed · {ungrouped:N0} faces not grouped"
                    : unnamed > 0 ? (unnamed == 1 ? "1 person needs a name" : $"{unnamed} people need names")
                    : (ungrouped == 1 ? "1 face isn't grouped yet" : $"{ungrouped:N0} faces aren't grouped yet");
        ToNameDetail = "Name them one by one, or browse the ungrouped faces.";
        UngroupedText = ungrouped == 1 ? "1 face isn't grouped yet" : $"{ungrouped:N0} faces aren't grouped yet";
        IsEmpty = _all.Count == 0 && !HasUngrouped;
        HasLoaded = true;
        Subtitle = IsEmpty ? "Scan your library or tag a photo to meet your people" : unnamed > 0 ? "Name people so they're recognised in every photo" : "Everyone is named";
        await ShowCachedDuplicatesAsync();   // never searches by itself: the user starts that with "Check now"
    }

    /// <summary>Next page of people: the cards appear at once, pictures fill in behind them.</summary>
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_loadingMore || People.Count >= _all.Count) return;
        _loadingMore = true; IsLoadingMore = true;
        var gen = _generation;
        try
        {
            var start = People.Count;
            var batch = new List<PersonItem>();
            for (var i = start; i < Math.Min(_all.Count, start + PageSize); i++)
            {
                var x = _all[i];
                batch.Add(new PersonItem
                {
                    IsLocked = _unlocked != null && !_unlocked.Contains(x.Id),
                    Id = x.Id, IsNamed = x.IsNamed, FaceId = x.RepresentativeFaceId, IsFavorite = x.IsFavorite,
                    Title = _unlocked != null && !_unlocked.Contains(x.Id) ? "🔒 Locked" : x.IsNamed ? x.DisplayName! : $"Person {i + 1}",
                    CountText = _unlocked != null && !_unlocked.Contains(x.Id) ? "Unlock to open" : x.PhotoCount == 1 ? "1 photo" : $"{x.PhotoCount} photos"
                });
            }
            if (gen != _generation) return;
            foreach (var b in batch) People.Add(b);
            _ = FillAsync(batch, gen, first: start == 0);
        }
        finally { _loadingMore = false; IsLoadingMore = false; }
    }

    private async Task FillAsync(List<PersonItem> batch, int gen, bool first)
    {
        var n = 0;
        foreach (var item in batch)
        {
            if (gen != _generation) return;
            if (PageToken.IsCancellationRequested) { WasInterrupted = true; _loadedStamp = null; return; }
            // One bad thumbnail must never stop the rest of the batch loading — otherwise every card after it
            // is stuck spinning forever (IsLoading stays true since neither Thumbnail nor Failed ever gets set).
            try
            {
                var fid = item.FaceId;
                var locked = item.IsLocked;
                var tp = fid is { } f ? await Task.Run(() => { var path = thumbs.GetFaceThumbnailPath(f); return locked ? FaceBlur.Get(path) : path; }) : null;
                if (tp == null) item.Failed = true; else item.Thumbnail = ImageSource.FromFile(tp);
            }
            catch { item.Failed = true; }
            if (++n % 8 == 0) await Task.Yield();
        }
        if (first && gen == _generation)
            AvatarSources = People.Where(x => x.Thumbnail != null).Select(x => x.Thumbnail!).Take(6).ToList();
    }

    /// <summary>On page load: if a search already ran and nothing changed since, show its result; otherwise offer "Check now".</summary>
    private async Task ShowCachedDuplicatesAsync()
    {
        CanCheckDuplicates = _all.Count >= 2;
        if (!CanCheckDuplicates || IsChecking) return;
        if (await merges.IsUpToDateAsync()) { ApplyDuplicateResult(merges.Latest.Count); return; }
        HasSuggestions = false; HasChecked = false;
        BannerTitle = "Look for duplicates"; BannerDetail = "Find people who may be the same person. Runs only when you ask.";
    }

    private void ApplyDuplicateResult(int count)
    {
        HasChecked = true;
        HasSuggestions = count > 0;
        BannerTitle = count == 0 ? "No duplicates found" : count == 1 ? "Found 1 possible match" : $"Found {count} possible matches";
        BannerDetail = count == 0 ? "Everyone looks like a different person." : "These people look like the same person. Review them one by one.";
    }

    [RelayCommand] private Task CheckNowAsync() => CheckForDuplicatesAsync();

    /// <summary>Looks for people who may be the same person and says how many it found.</summary>
    private async Task CheckForDuplicatesAsync()
    {
        _checkCts?.Cancel();
        var cts = _checkCts = new CancellationTokenSource();
        if (_all.Count < 2) { IsChecking = false; HasSuggestions = false; return; }
        IsChecking = true; HasSuggestions = false; CheckProgress = 0;
        BannerTitle = "Checking for duplicates…"; BannerDetail = $"0 of {_all.Count} people";
        var progress = new Progress<(int Done, int Total)>(p =>
        {
            if (cts.IsCancellationRequested) return;
            CheckProgress = p.Total == 0 ? 0 : (double)p.Done / p.Total;
            BannerDetail = $"{p.Done} of {p.Total} people";
        });
        try
        {
            var found = await Task.Run(() => merges.FindAsync(progress, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            ApplyDuplicateResult(found.Count);
        }
        catch (OperationCanceledException) { }
        catch { HasSuggestions = false; }
        finally { if (_checkCts == cts) IsChecking = false; }
    }

    [RelayCommand]
    private Task StartNamingAsync() => Shell.Current.GoToAsync("naming");

    [RelayCommand]
    private Task ViewUngroupedAsync() => Shell.Current.GoToAsync("unsorted");

    [RelayCommand]
    private Task ReviewMergesAsync() => Shell.Current.GoToAsync("merge");

    [RelayCommand]
    private async Task OpenAsync(PersonItem item)
    {
        if (item.IsLocked) { await Paywall.OpenAsync("Opening every person"); return; }
        if (MergeMode) { item.IsChecked = !item.IsChecked; MergeHint = $"{People.Count(p => p.IsChecked)} selected"; return; }
        await Shell.Current.GoToAsync("person", new Dictionary<string, object> { ["personId"] = item.Id.ToString() });
    }

    [RelayCommand]
    private void ToggleMerge()
    {
        MergeMode = !MergeMode;
        foreach (var p in People) p.IsChecked = false;
        MergeHint = "Select people to merge or stop tracking";
    }

    [RelayCommand] private async Task OpenCleanupAsync()
    {
        if (!gate.IsPremium) { await Paywall.OpenAsync("Cleaning up many people at once"); return; }
        await Shell.Current.GoToAsync("cleanup");
    }
    [RelayCommand] private Task OpenIgnoredAsync() => Shell.Current.GoToAsync("ignored");
    [RelayCommand] private Task OpenTrashAsync() => Shell.Current.GoToAsync("trash");
    [RelayCommand] private Task OpenMergeHistoryAsync() => Shell.Current.GoToAsync("mergehistory");

    /// <summary>The "⋯" on a person's card: a quick way to merge, stop tracking or remove one person without
    /// entering multi-select mode first.</summary>
    [RelayCommand]
    private async Task PersonActionsAsync(PersonItem item)
    {
        if (item.IsLocked) { await Paywall.OpenAsync("Managing every person"); return; }
        if (MergeMode) return;
        var choice = await Shell.Current.DisplayActionSheet(item.Title, "Cancel", null, item.IsFavorite ? "Remove from favourites" : "Add to favourites", "Merge with…", "Stop tracking", "Remove");
        switch (choice)
        {
            case "Add to favourites":
            case "Remove from favourites":
                item.IsFavorite = !item.IsFavorite;
                await personService.SetFavoriteAsync(item.Id, item.IsFavorite);
                _loadedStamp = await persons.GetChangeStampAsync();
                break;
            case "Merge with…": await QuickMergeAsync(item); break;
            case "Stop tracking": await QuickStopTrackingAsync(item); break;
            case "Remove": await QuickRemoveAsync(item); break;
        }
    }

    private async Task QuickMergeAsync(PersonItem item)
    {
        var others = _all.Where(p => p.Id != item.Id).ToList();
        if (others.Count == 0) { await Shell.Current.AlertAsync("Nobody to merge with", "There's only one person right now.", "OK"); return; }
        var names = others.Select((p, i) => p.IsNamed ? p.DisplayName! : $"Person {_all.IndexOf(p) + 1}").ToArray();
        var pick = await Shell.Current.DisplayActionSheet("Merge with…", "Cancel", null, names);
        if (pick is null or "Cancel") return;
        var idx = Array.IndexOf(names, pick);
        if (idx < 0) return;
        var other = others[idx];

        if (!item.IsNamed && !other.IsNamed)
        {
            await Shell.Current.AlertAsync("Name them first", "At least one of these two needs a name before they can be merged.", "OK");
            return;
        }
        var itemIsTarget = item.IsNamed;
        var targetId = itemIsTarget ? item.Id : other.Id;
        var sourceId = itemIsTarget ? other.Id : item.Id;
        var targetTitle = itemIsTarget ? item.Title : (other.DisplayName ?? "them");
        var ok = await Shell.Current.AlertAsync("Merge people", $"Merge into “{targetTitle}”?", "Merge", "Cancel");
        if (!ok) return;

        MergeReceipt receipt;
        try { receipt = await personService.MergeAsync(targetId, [sourceId]); }
        catch (PremiumRequiredException pre) { await Paywall.OpenAsync(pre.Feature); return; }
        await LoadAsync();
        _undo = () => personService.UndoMergeAsync(receipt);
        ReceiptText = $"Merged into “{targetTitle}”.";
        HasReceipt = true;
    }

    private async Task QuickStopTrackingAsync(PersonItem item)
    {
        var ok = await Shell.Current.AlertAsync("Stop tracking",
            $"Hide {item.Title} from People and suggestions? New photos of them are quietly filed under them. You can undo this from “Stopped tracking”.", "Stop tracking", "Cancel");
        if (!ok) return;
        try { await personService.SetIgnoredAsync([item.Id], true); }
        catch (PremiumRequiredException pre) { await Paywall.OpenAsync(pre.Feature); return; }
        await RemoveLocallyAsync([item.Id]);
    }

    private async Task QuickRemoveAsync(PersonItem item)
    {
        var ok = await Shell.Current.AlertAsync("Remove person",
            $"Remove {item.Title}? They'll be kept in “Recently removed” for {PersonService.TrashRetentionDays} days in case you change your mind.", "Remove", "Cancel");
        if (!ok) return;
        try { await personService.DeletePersonAsync(item.Id); }
        catch (PremiumRequiredException pre) { await Paywall.OpenAsync(pre.Feature); return; }
        await RemoveLocallyAsync([item.Id]);
    }

    /// <summary>Hide the ticked people everywhere (people list, suggestions, naming). Reversible from "Stopped tracking".</summary>
    [RelayCommand]
    private async Task StopTrackingSelectedAsync()
    {
        var chosen = People.Where(p => p.IsChecked).ToList();
        if (chosen.Count == 0) { MergeHint = "Tick the people you don't want to track"; return; }
        var ok = await Shell.Current.AlertAsync("Stop tracking",
            $"Hide {chosen.Count:N0} {(chosen.Count == 1 ? "person" : "people")} from People and suggestions? New photos of them are quietly filed under them. You can undo this from “Stopped tracking”.", "Stop tracking", "Cancel");
        if (!ok) return;
        try { await personService.SetIgnoredAsync(chosen.Select(c => c.Id), true); }
        catch (PremiumRequiredException pre) { await Paywall.OpenAsync(pre.Feature); return; }
        MergeMode = false;
        await RemoveLocallyAsync(chosen.Select(c => c.Id).ToList());
    }

    [RelayCommand]
    private async Task ConfirmMergeAsync()
    {
        var chosen = People.Where(p => p.IsChecked).ToList();
        if (chosen.Count < 2) { MergeHint = "Pick at least two people"; return; }
        // Keep the named one (or the first) as the survivor.
        var target = chosen.FirstOrDefault(c => c.IsNamed) ?? chosen[0];
        var sources = chosen.Where(c => c != target).ToList();
        var ok = await Shell.Current.AlertAsync("Merge people",
            $"Merge {chosen.Count} people into “{target.Title}”?", "Merge", "Cancel");
        if (!ok) return;
        MergeReceipt receipt;
        try { receipt = await personService.MergeAsync(target.Id, sources.Select(c => c.Id)); }
        catch (PremiumRequiredException pre) { await Paywall.OpenAsync(pre.Feature); return; }
        MergeMode = false;
        await LoadAsync();
        _undo = () => personService.UndoMergeAsync(receipt);
        ReceiptText = $"Merged {sources.Count + 1} people into “{target.Title}”.";
        HasReceipt = true;
    }

    [RelayCommand]
    private async Task UndoAsync()
    {
        if (_undo is not { } undo) return;
        _undo = null; HasReceipt = false;
        await undo();
        await LoadAsync();
    }

    [RelayCommand] private void DismissReceipt() { HasReceipt = false; _undo = null; }
}
