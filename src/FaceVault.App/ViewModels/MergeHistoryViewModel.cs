using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FaceVault.Core.Data.Repositories;

namespace FaceVault.App.ViewModels;

public sealed record MergeHistoryItem(string Title, string Detail, string When);

/// <summary>A view-only audit trail of merges: who got merged into whom, and when. Names are a snapshot taken at
/// merge time, so this still reads sensibly after later renames. Not a second undo mechanism — undo a merge from
/// its own banner right after it happens, or fix an individual face later from Confirmed → Move/Remove.</summary>
public sealed partial class MergeHistoryViewModel(MergeHistoryRepository history) : BusyViewModel
{
    public ObservableCollection<MergeHistoryItem> Items { get; } = [];
    [ObservableProperty] private bool isEmpty = true;

    public async Task LoadAsync()
    {
        Items.Clear();
        foreach (var e in await history.GetRecentAsync())
        {
            var sources = e.SourceNames.Split("; ", StringSplitOptions.RemoveEmptyEntries);
            var who = sources.Length == 1 ? sources[0] : $"{sources.Length} people";
            Items.Add(new MergeHistoryItem(
                $"{who} → {e.TargetName}",
                $"{e.FaceCount} {(e.FaceCount == 1 ? "face" : "faces")} moved" + (sources.Length > 1 ? $" · {string.Join(", ", sources)}" : ""),
                When(e.MergedAt.ToLocalTime())));
        }
        IsEmpty = Items.Count == 0;
    }

    private static string When(DateTime local)
    {
        var day = local.Date == DateTime.Today ? "Today" : local.Date == DateTime.Today.AddDays(-1) ? "Yesterday"
                : local.Year == DateTime.Today.Year ? local.ToString("MMM d") : local.ToString("MMM d, yyyy");
        return $"{day} · {local:h:mm tt}";
    }
}
