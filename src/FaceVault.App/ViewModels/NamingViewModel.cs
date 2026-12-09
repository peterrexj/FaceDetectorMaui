using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

/// <summary>Guided "who is this?" flow: unnamed people first, then faces that weren't grouped. Shows "3 of 12" and a summary at the end.</summary>
public sealed partial class NamingViewModel(
    NamingService naming, PersonRepository persons, FaceRepository faces, IPhotoThumbnailStore thumbs, DeepMatchService deep) : BusyViewModel
{
    private List<NamingItem> _queue = [];
    private NamingItem? _current;
    private int _total, _named, _merged, _skipped;
    private List<string> _known = [];

    public ObservableCollection<SampleFace> Samples { get; } = [];
    public ObservableCollection<string> Suggestions { get; } = [];

    [ObservableProperty] private string stepText = "";
    [ObservableProperty] private double progress;
    [ObservableProperty] private ImageSource? avatar;
    [ObservableProperty] private string title = "";
    [ObservableProperty] private string detail = "";
    [ObservableProperty] private string nameText = "";
    [ObservableProperty] private bool hasSuggestions;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsReviewing))] private bool isDone;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string summaryTitle = "";
    [ObservableProperty] private string summaryText = "";
    public bool IsReviewing => !IsDone;

    // "N more faces look like X" - offered after each name, opens Deep match with X preselected.
    [ObservableProperty] private bool hasMoreLike;
    [ObservableProperty] private string moreLikeText = "";
    private (string PhotoId, Guid FaceId, Guid PersonId)? _more;
    private int _moreVersion;

    partial void OnNameTextChanged(string value)
    {
        var q = (value ?? "").Trim();
        var wanted = q.Length == 0 ? [] : _known.Where(n => !n.Equals(q, StringComparison.OrdinalIgnoreCase) && n.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(n => n.StartsWith(q, StringComparison.OrdinalIgnoreCase)).ThenBy(n => n).Take(5).ToList();
        if (!wanted.SequenceEqual(Suggestions)) { Suggestions.Clear(); foreach (var n in wanted) Suggestions.Add(n); }
        HasSuggestions = Suggestions.Count > 0;
    }

    public async Task LoadAsync()
    {
        _named = _merged = _skipped = 0; IsDone = false;
        _queue = await naming.BuildQueueAsync();
        _total = _queue.Count;
        await NextAsync();
    }

    private async Task NextAsync()
    {
        if (_queue.Count == 0) { Finish(); return; }
        _current = _queue[0];
        var done = _total - _queue.Count;
        StepText = $"{done + 1} of {_total}";
        Progress = (double)done / _total;
        _known = (await persons.GetAllAsync()).Where(p => p.IsNamed).Select(p => p.DisplayName!).OrderBy(n => n).ToList();
        NameText = "";
        Samples.Clear();

        if (_current.PersonId is { } pid)
        {
            var fs = await faces.GetForPersonAsync(pid);
            var paths = fs.Select(f => thumbs.GetFaceThumbnailPath(f.Id)).Where(x => x != null).Take(5).Select(x => ImageSource.FromFile(x!)).ToList();
            Avatar = paths.FirstOrDefault();
            if (paths.Count > 1) for (var i = 0; i < paths.Count; i++) Samples.Add(new SampleFace(paths[i]) { IsSelected = i == 0 });
            var photos = fs.Select(f => f.PhotoId).Distinct().Count();
            Title = "Who is this?";
            Detail = photos == 1 ? "Appears in 1 photo" : $"Appears in {photos} photos";
        }
        else
        {
            var tp = thumbs.GetFaceThumbnailPath(_current.FaceId!.Value);
            Avatar = tp == null ? null : ImageSource.FromFile(tp);
            Title = "Who is this?";
            Detail = "Seen once — not matched to anyone yet";
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (_current == null || IsBusy || string.IsNullOrWhiteSpace(NameText)) return;
        IsBusy = true;
        try
        {
            var typed = NameText.Trim();
            var result = await naming.NameAsync(_current, NameText);
            if (result.Outcome == NamingOutcome.MergedIntoExisting) _merged++; else _named++;
            _queue.RemoveAt(0);
            await NextAsync();
            _ = ShowMoreLikeAsync(result, typed);
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
        finally { IsBusy = false; }
    }

    private async Task ShowMoreLikeAsync(NamingResult r, string name)
    {
        var version = ++_moreVersion;
        HasMoreLike = false; _more = null;
        try
        {
            if (r.FaceId is not { } fid) return;
            var face = await faces.GetAsync(fid);
            if (face == null) return;
            var n = await deep.CountMoreAsync(fid, r.PersonId);
            if (version != _moreVersion || n <= 0) return;
            _more = (face.PhotoId, fid, r.PersonId);
            MoreLikeText = $"{n} more face{(n == 1 ? "" : "s")} look like {name} · Review";
            HasMoreLike = true;
        }
        catch { /* the banner is a nicety */ }
    }

    [RelayCommand]
    private async Task ReviewMoreAsync()
    {
        if (_more is not { } m) return;
        HasMoreLike = false;
        await Shell.Current.GoToAsync("deepmatch", new Dictionary<string, object> { ["photoId"] = m.PhotoId, ["faceId"] = m.FaceId.ToString(), ["personId"] = m.PersonId.ToString() });
    }

    [RelayCommand]
    private void SelectSample(SampleFace? s)
    {
        if (s == null) return;
        foreach (var x in Samples) x.IsSelected = ReferenceEquals(x, s);
        Avatar = s.Source;
    }

    [RelayCommand]
    private async Task PickAsync(string name) { NameText = name; await SaveAsync(); }

    [RelayCommand]
    private async Task SkipAsync()
    {
        if (_current == null || IsBusy) return;
        _skipped++; _queue.RemoveAt(0);
        await NextAsync();
    }

    /// <summary>See the photo this face (or this person's best face) came from, for context.</summary>
    [RelayCommand]
    private async Task OpenPhotoAsync()
    {
        if (_current == null) return;
        if (_current.FaceId is { } fid && _current.PhotoId != null)
            await Shell.Current.GoToAsync("photo", new Dictionary<string, object> { ["photoId"] = _current.PhotoId, ["faceId"] = fid.ToString() });
        else if (_current.PersonId is { } pid)
            await Shell.Current.GoToAsync("person", new Dictionary<string, object> { ["personId"] = pid.ToString() });
    }

    [RelayCommand]
    private Task DoneAsync() => Shell.Current.GoToAsync("..");

    private void Finish()
    {
        IsDone = true; Progress = 1; StepText = "All done";
        SummaryTitle = _total == 0 ? "Everyone is named" : "Nicely done";
        var parts = new List<string>();
        if (_named > 0) parts.Add($"Named {_named}");
        if (_merged > 0) parts.Add($"Joined {_merged} to people you already named");
        if (_skipped > 0) parts.Add($"Skipped {_skipped}");
        SummaryText = parts.Count == 0 ? "There's nobody left to name." : string.Join(" · ", parts);
    }
}

public sealed partial class SampleFace(ImageSource source) : BusyViewModel
{
    public ImageSource Source { get; } = source;
    [ObservableProperty] private bool isSelected;
}
