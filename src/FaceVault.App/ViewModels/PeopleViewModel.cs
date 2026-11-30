using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class PersonItem : ObservableObject
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public bool IsNamed { get; init; }
    public string CountText { get; init; } = "";
    public ImageSource? Thumbnail { get; init; }
    [ObservableProperty] private bool isChecked;
}

public sealed partial class PeopleViewModel(
    PersonRepository persons, PersonService personService, IPhotoThumbnailStore thumbs, MergeSuggestionService merges, FaceRepository faces, QuickConfirmService quick) : ObservableObject
{
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowNextSteps))] private bool hasQuickConfirm;
    [ObservableProperty] private string quickConfirmTitle = "";
    [RelayCommand] private Task QuickConfirmAsync() => Shell.Current.GoToAsync("quickconfirm");
    private CancellationTokenSource? _checkCts;
    public ObservableCollection<PersonItem> People { get; } = [];
    [ObservableProperty] private bool isEmpty = true;
    [ObservableProperty] private bool mergeMode;
    [ObservableProperty] private string subtitle = "";
    [ObservableProperty] private string mergeHint = "Select two or more people to merge";

    // "Found x" banner: shown while checking (with x/y progress) and when matches were found.
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowBanner), nameof(ShowNextSteps))] private bool isChecking;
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
    public bool ShowBanner => (IsChecking || HasSuggestions) && !MergeMode;
    public bool ShowNextSteps => (HasToName || ShowBanner || HasQuickConfirm) && !MergeMode;
    partial void OnMergeModeChanged(bool value) { OnPropertyChanged(nameof(ShowBanner)); OnPropertyChanged(nameof(ShowNextSteps)); }
    partial void OnHasToNameChanged(bool value) => OnPropertyChanged(nameof(ShowNextSteps));

    public async Task LoadAsync()
    {
        var list = await persons.GetSummariesAsync();
        People.Clear();
        var unnamed = 0;
        foreach (var s in list.Where(s => s.FaceCount > 0))
        {
            if (!s.IsNamed) unnamed++;
            var tp = s.RepresentativeFaceId is { } fid ? thumbs.GetFaceThumbnailPath(fid) : null;
            People.Add(new PersonItem
            {
                Id = s.Id, IsNamed = s.IsNamed, Title = s.IsNamed ? s.DisplayName! : $"Person {People.Count + 1}",
                CountText = s.PhotoCount == 1 ? "1 photo" : $"{s.PhotoCount} photos",
                Thumbnail = tp == null ? null : ImageSource.FromFile(tp)
            });
        }
        var ungrouped = await faces.CountUnassignedAsync();
        HasUngrouped = ungrouped > 0;
        AvatarSources = People.Where(x => x.Thumbnail != null).Select(x => x.Thumbnail!).Take(6).ToList(); PeopleTotalInt = People.Count;
        PeopleCount = People.Count.ToString("N0"); NamedCount = (People.Count - unnamed).ToString("N0"); ToNameCount = (unnamed + ungrouped).ToString("N0"); UnnamedCount = unnamed.ToString("N0"); UngroupedCount = ungrouped.ToString("N0");
        HasToName = unnamed > 0 || ungrouped > 0;
        var pending = await quick.CountAsync();
        HasQuickConfirm = pending > 0;
        QuickConfirmTitle = pending == 1 ? "1 likely match to confirm" : $"{pending:N0} likely matches to confirm";
        ToNameTitle = unnamed > 0 && ungrouped > 0 ? $"{unnamed} unnamed · {ungrouped:N0} faces not grouped"
                    : unnamed > 0 ? (unnamed == 1 ? "1 person needs a name" : $"{unnamed} people need names")
                    : (ungrouped == 1 ? "1 face isn't grouped yet" : $"{ungrouped:N0} faces aren't grouped yet");
        ToNameDetail = "Name them one by one, or browse the ungrouped faces.";
        UngroupedText = ungrouped == 1 ? "1 face isn't grouped yet" : $"{ungrouped:N0} faces aren't grouped yet";
        IsEmpty = People.Count == 0 && !HasUngrouped;
        Subtitle = IsEmpty ? "Scan your library or tag a photo to meet your people" : unnamed > 0 ? "Name people so they're recognised in every photo" : "Everyone is named";
        _ = CheckForDuplicatesAsync();   // background; the banner reports progress
    }

    /// <summary>Looks for people who may be the same person and says how many it found.</summary>
    private async Task CheckForDuplicatesAsync()
    {
        _checkCts?.Cancel();
        var cts = _checkCts = new CancellationTokenSource();
        if (People.Count < 2) { IsChecking = false; HasSuggestions = false; return; }
        IsChecking = true; HasSuggestions = false; CheckProgress = 0;
        BannerTitle = "Checking for duplicates…"; BannerDetail = $"0 of {People.Count} people";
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
            HasSuggestions = found.Count > 0;
            BannerTitle = found.Count == 1 ? "Found 1 possible match" : $"Found {found.Count} possible matches";
            BannerDetail = "These people look like the same person. Review them one by one.";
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
        if (MergeMode) { item.IsChecked = !item.IsChecked; MergeHint = $"{People.Count(p => p.IsChecked)} selected"; return; }
        await Shell.Current.GoToAsync("person", new Dictionary<string, object> { ["personId"] = item.Id.ToString() });
    }

    [RelayCommand]
    private void ToggleMerge()
    {
        MergeMode = !MergeMode;
        foreach (var p in People) p.IsChecked = false;
        MergeHint = "Select two or more people to merge";
    }

    [RelayCommand]
    private async Task ConfirmMergeAsync()
    {
        var chosen = People.Where(p => p.IsChecked).ToList();
        if (chosen.Count < 2) { MergeHint = "Pick at least two people"; return; }
        // Keep the named one (or the first) as the survivor.
        var target = chosen.FirstOrDefault(c => c.IsNamed) ?? chosen[0];
        var ok = await Shell.Current.DisplayAlertAsync("Merge people",
            $"Merge {chosen.Count} people into “{target.Title}”?", "Merge", "Cancel");
        if (!ok) return;
        await personService.MergeAsync(target.Id, chosen.Where(c => c != target).Select(c => c.Id));
        MergeMode = false;
        await LoadAsync();
    }
}
