using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

/// <summary>One side of a suggested merge.</summary>
public sealed class MergeCard
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public bool IsNamed { get; init; }
    public int FaceCount { get; init; }
    public string CountText { get; init; } = "";
    public ImageSource? Avatar { get; init; }
    public IReadOnlyList<ImageSource> Samples { get; init; } = [];
}

/// <summary>
/// Guided "are these the same person?" review: works through the suggestions one at a time with a
/// "2 of 5" counter and ends with a summary. Nothing merges without a tap.
/// </summary>
public sealed partial class MergeReviewViewModel(
    MergeSuggestionService suggestions, PersonService personService, PersonRepository persons, FaceRepository faces, IPhotoThumbnailStore thumbs) : BusyViewModel
{
    private readonly List<MergeSuggestion> _queue = [];
    private int _merged, _separate, _skipped;
    private MergeSuggestion? _current;

    [ObservableProperty] private MergeCard? left;
    [ObservableProperty] private MergeCard? right;
    [ObservableProperty] private string stepText = "";
    [ObservableProperty] private double progress;
    [ObservableProperty] private string scoreText = "";
    [ObservableProperty] private Color scoreColor = Colors.Gray;
    [ObservableProperty] private string nameText = "";
    [ObservableProperty] private bool askName;          // only when neither is named yet
    [ObservableProperty] private string mergeButtonText = "Same person — merge";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsReviewing))] private bool isDone;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string summaryTitle = "";
    [ObservableProperty] private string summaryText = "";
    [ObservableProperty] private bool hasReceipt;
    [ObservableProperty] private string receiptText = "";
    private MergeReceipt? _lastMerge;
    public bool IsReviewing => !IsDone;

    private int _total;

    public async Task LoadAsync()
    {
        _queue.Clear(); _merged = _separate = _skipped = 0;
        _queue.AddRange(suggestions.Latest);
        _total = _queue.Count; IsDone = false;
        await NextAsync();
    }

    private async Task NextAsync()
    {
        // Drop pairs whose people no longer exist (e.g. merged away earlier in this review).
        while (_queue.Count > 0)
        {
            var s = _queue[0];
            if (await persons.GetAsync(s.AId) != null && await persons.GetAsync(s.BId) != null) break;
            _queue.RemoveAt(0); _total--;
        }
        if (_queue.Count == 0) { Finish(); return; }

        _current = _queue[0];
        var done = _total - _queue.Count;
        StepText = $"{done + 1} of {_total}";
        Progress = _total == 0 ? 0 : (double)done / _total;
        var a = await CardAsync(_current.AId); var b = await CardAsync(_current.BId);
        // Put the better-known person on the left (named first, then more faces).
        if (!a.IsNamed && b.IsNamed || a.IsNamed == b.IsNamed && b.FaceCount > a.FaceCount) (a, b) = (b, a);
        Left = a; Right = b;
        AskName = !a.IsNamed && !b.IsNamed; NameText = "";
        MergeButtonText = a.IsNamed ? $"Same person — merge into {a.Title}" : "Same person — merge";
        var pct = (int)Math.Round(Math.Clamp(_current.Score, 0, 1) * 100);
        (ScoreText, ScoreColor) = _current.Strength switch
        {
            MergeStrength.VeryLikely => ($"Very likely the same · {pct}% similar", Res("FaceAppSuccess", Colors.Green)),
            MergeStrength.Likely => ($"Likely the same · {pct}% similar", Res("FaceAppAccent", Colors.Teal)),
            _ => ($"Possibly the same · {pct}% similar", Res("FaceAppWarning", Colors.Orange))
        };
    }

    private async Task<MergeCard> CardAsync(Guid personId)
    {
        var p = await persons.GetAsync(personId);
        var sum = (await persons.GetSummariesAsync()).FirstOrDefault(s => s.Id == personId);
        var fs = (await faces.GetForPersonAsync(personId)).Take(4).ToList();
        var paths = fs.Select(f => thumbs.GetFaceThumbnailPath(f.Id)).Where(x => x != null).Select(x => ImageSource.FromFile(x!)).ToList();
        var photos = sum?.PhotoCount ?? 0;
        return new MergeCard
        {
            Id = personId, IsNamed = p?.IsNamed == true, Title = p?.IsNamed == true ? p.DisplayName! : "Unnamed person",
            FaceCount = sum?.FaceCount ?? fs.Count,
            CountText = photos == 1 ? "1 photo" : $"{photos} photos",
            Avatar = paths.FirstOrDefault(), Samples = paths
        };
    }

    [RelayCommand]
    private async Task MergeAsync()
    {
        if (_current == null || Left == null || Right == null || IsBusy) return;
        IsBusy = true;
        try
        {
            var target = Left.Id; var source = Right.Id; var targetTitle = !string.IsNullOrWhiteSpace(NameText) ? NameText : Left.Title;
            _lastMerge = await personService.MergeAsync(target, [source]);
            if (AskName && !string.IsNullOrWhiteSpace(NameText)) await personService.RenameAsync(target, NameText);
            ReceiptText = $"Merged into “{targetTitle}”."; HasReceipt = true;
            _merged++;
            // Other suggestions that mentioned the absorbed person now point at the survivor.
            for (var i = 1; i < _queue.Count; i++)
            {
                var s = _queue[i];
                _queue[i] = new MergeSuggestion(s.AId == source ? target : s.AId, s.BId == source ? target : s.BId, s.Score);
            }
            _queue.RemoveAt(0);
            for (var i = _queue.Count - 1; i >= 0; i--)       // pairs that collapsed to one person, and duplicates
                if (_queue[i].AId == _queue[i].BId || _queue.Take(i).Any(o => SamePair(o, _queue[i]))) { _queue.RemoveAt(i); _total--; }
            await NextAsync();
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task DifferentAsync()
    {
        if (_current == null || IsBusy) return;
        IsBusy = true;
        try
        {
            await suggestions.DismissAsync(_current.AId, _current.BId);   // never suggested again
            _separate++; _queue.RemoveAt(0);
            await NextAsync();
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task SkipAsync()
    {
        if (_current == null || IsBusy) return;
        _skipped++; _queue.RemoveAt(0);                              // not dismissed: it'll be offered again next time
        await NextAsync();
    }

    [RelayCommand]
    private Task DoneAsync() => Shell.Current.GoToAsync("..");

    /// <summary>Undoes only the most recent merge made during this review. Safe even after moving on to later pairs.</summary>
    [RelayCommand]
    private async Task UndoAsync()
    {
        if (_lastMerge is not { } receipt || IsBusy) return;
        IsBusy = true;
        try
        {
            await personService.UndoMergeAsync(receipt);
            _lastMerge = null; HasReceipt = false; _merged--;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand] private void DismissReceipt() { HasReceipt = false; }

    private void Finish()
    {
        IsDone = true; Progress = 1; StepText = "All done";
        SummaryTitle = _total == 0 ? "Nothing to review" : "All reviewed";
        var parts = new List<string>();
        if (_merged > 0) parts.Add($"Merged {_merged}");
        if (_separate > 0) parts.Add($"Kept {_separate} separate");
        if (_skipped > 0) parts.Add($"Skipped {_skipped}");
        SummaryText = parts.Count == 0 ? "No more people look alike." : string.Join(" · ", parts);
    }

    private static bool SamePair(MergeSuggestion a, MergeSuggestion b) => (a.AId == b.AId && a.BId == b.BId) || (a.AId == b.BId && a.BId == b.AId);

    private static Color Res(string key, Color fallback)
        => Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c ? c : fallback;
}
