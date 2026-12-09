using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.App.Controls;
using FaceVault.App.Services;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

/// <summary>
/// Bulk "stop tracking" / "remove" for thousands of people: filter to the likely junk (unnamed, few photos),
/// select everything that matches in one tap, then act. Both actions are reversible
/// (Stopped tracking / Recently removed), so nothing here deletes a photo.
/// </summary>
public sealed partial class CleanupPeopleViewModel(PersonRepository persons, PersonService personService, IPhotoThumbnailStore thumbs, FreeTierService gate) : BusyViewModel
{
    private const int PageSize = 60;
    private List<PersonSummary> _all = [];
    private List<PersonSummary> _view = [];
    private readonly HashSet<Guid> _selected = [];
    private int _generation;
    private bool _loadingMore;

    public ObservableCollection<PersonItem> People { get; } = [];
    public string[] Filters { get; } = ["Everyone", "Unnamed", "Named", "Only 1 photo", "2 photos or fewer", "5 photos or fewer", "Unnamed, 2 photos or fewer"];
    [ObservableProperty] private int filterIndex = 1;
    [ObservableProperty] private string summary = "";
    [ObservableProperty] private string selectionText = "Nothing selected";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanAct))] private bool hasSelection;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanAct))] private bool isActing;
    [ObservableProperty] private double actProgress;
    [ObservableProperty] private string actText = "";
    public bool CanAct => HasSelection && !IsActing;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private bool isLoadingMore;
    [ObservableProperty] private string? resultText;
    [ObservableProperty] private bool hasResult;

    partial void OnFilterIndexChanged(int value) { if (_all.Count > 0) Rebuild(); }

    public async Task LoadAsync()
    {
        if (!gate.IsPremium)
        {
            await Shell.Current.GoToAsync("..");
            await Paywall.OpenAsync("Cleaning up many people at once");
            return;
        }
        await RunAsync("Loading people…", async () =>
        {
            _all = (await persons.GetSummariesAsync()).Where(x => x.FaceCount > 0).OrderBy(x => x.PhotoCount).ThenBy(x => x.Id).ToList();
            _selected.RemoveWhere(id => _all.All(x => x.Id != id));
            Rebuild();
        });
    }

    private bool Matches(PersonSummary x) => FilterIndex switch
    {
        1 => !x.IsNamed,
        2 => x.IsNamed,
        3 => x.PhotoCount <= 1,
        4 => x.PhotoCount <= 2,
        5 => x.PhotoCount <= 5,
        6 => !x.IsNamed && x.PhotoCount <= 2,
        _ => true
    };

    private void Rebuild()
    {
        _generation++;
        _view = _all.Where(Matches).ToList();
        People.Clear(); _loadingMore = false;
        IsEmpty = _view.Count == 0;
        Summary = _view.Count == 1 ? "1 person matches" : $"{_view.Count:N0} people match";
        _ = LoadMoreAsync();
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var inView = _view.Count(x => _selected.Contains(x.Id));
        HasSelection = _selected.Count > 0;
        SelectionText = _selected.Count == 0 ? "Nothing selected"
            : inView == _selected.Count ? $"{_selected.Count:N0} selected"
            : $"{_selected.Count:N0} selected ({inView:N0} in this list)";
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (_loadingMore || People.Count >= _view.Count) return;
        _loadingMore = true; IsLoadingMore = true;
        var gen = _generation;
        try
        {
            var batch = new List<PersonItem>();
            for (var i = People.Count; i < Math.Min(_view.Count, People.Count + PageSize); i++)
            {
                var x = _view[i];
                batch.Add(new PersonItem
                {
                    Id = x.Id, IsNamed = x.IsNamed, FaceId = x.RepresentativeFaceId, IsChecked = _selected.Contains(x.Id),
                    Title = x.IsNamed ? x.DisplayName! : "Unnamed",
                    CountText = x.PhotoCount == 1 ? "1 photo" : $"{x.PhotoCount} photos"
                });
            }
            if (gen != _generation) return;
            foreach (var b in batch) People.Add(b);
            foreach (var item in batch)
            {
                if (gen != _generation || PageToken.IsCancellationRequested) break;
                try
                {
                    var fid = item.FaceId;
                    var tp = fid is { } f ? await Task.Run(() => thumbs.GetFaceThumbnailPath(f)) : null;
                    if (tp == null) item.Failed = true; else item.Thumbnail = ImageSource.FromFile(tp);
                }
                catch { item.Failed = true; }
            }
        }
        finally { _loadingMore = false; IsLoadingMore = false; }
    }

    [RelayCommand]
    private void Toggle(PersonItem item)
    {
        item.IsChecked = !item.IsChecked;
        if (item.IsChecked) _selected.Add(item.Id); else _selected.Remove(item.Id);
        UpdateSelection();
    }

    /// <summary>Everyone the current filter matches, including the ones not scrolled into view yet.</summary>
    [RelayCommand]
    private void SelectAll()
    {
        foreach (var x in _view) _selected.Add(x.Id);
        foreach (var p in People) p.IsChecked = true;
        UpdateSelection();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        _selected.Clear();
        foreach (var p in People) p.IsChecked = false;
        UpdateSelection();
    }

    [RelayCommand]
    private Task CleanupStopTrackingAsync() => ActAsync(
        "Stop tracking",
        n => $"Hide {n:N0} {(n == 1 ? "person" : "people")} from People and suggestions? New photos of them are quietly filed under them. You can undo this from “Stopped tracking” on the People tab.",
        async ids =>
        {
            const int Chunk = 100;
            for (var i = 0; i < ids.Count; i += Chunk)
            {
                await personService.SetIgnoredAsync(ids.Skip(i).Take(Chunk).ToList(), true);
                Report(Math.Min(ids.Count, i + Chunk), ids.Count, "Stopping tracking");
            }
        },
        n => $"Stopped tracking {n:N0} {(n == 1 ? "person" : "people")}. Undo from “Stopped tracking”.");

    private void Report(int done, int total, string verb)
    {
        ActProgress = total == 0 ? 0 : (double)done / total;
        ActText = $"{verb}… {done:N0} of {total:N0}";
    }

    [RelayCommand]
    private Task CleanupRemoveAsync() => ActAsync(
        "Remove",
        n => $"Remove {n:N0} {(n == 1 ? "person" : "people")}? They stay in “Recently removed” for {PersonService.TrashRetentionDays} days in case you change your mind. Your photos are never touched.",
        async ids =>
        {
            var done = 0;
            foreach (var id in ids)
            {
                PageToken.ThrowIfCancellationRequested();
                await personService.DeletePersonAsync(id);
                if (++done % 10 == 0 || done == ids.Count) { Report(done, ids.Count, "Removing"); await Task.Yield(); }
            }
        },
        n => $"Removed {n:N0} {(n == 1 ? "person" : "people")}. Restore from “Recently removed” within {PersonService.TrashRetentionDays} days.");

    private async Task ActAsync(string verb, Func<int, string> confirm, Func<List<Guid>, Task> act, Func<int, string> done)
    {
        var ids = _selected.ToList();
        if (ids.Count == 0) return;
        if (!await Shell.Current.AlertAsync(verb, confirm(ids.Count), verb, "Cancel")) return;
        if (IsActing) return;
        HasResult = false; ActProgress = 0; ActText = "Starting…"; IsActing = true;
        try
        {
            await act(ids);
            var gone = ids.ToHashSet();
            _all = _all.Where(x => !gone.Contains(x.Id)).ToList();
            _selected.Clear();
            Rebuild();
            ResultText = done(ids.Count); HasResult = true;
        }
        catch (PremiumRequiredException pre) { await Paywall.OpenAsync(pre.Feature); }
        catch (Exception e) { ResultText = "Stopped early: " + e.Message; HasResult = true; await LoadAsync(); }
        finally { IsActing = false; }
    }
}
