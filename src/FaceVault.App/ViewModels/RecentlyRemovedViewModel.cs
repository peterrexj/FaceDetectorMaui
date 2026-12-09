using FaceVault.App.Controls;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

public sealed partial class RemovedPersonItem : BusyViewModel
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public string CountText { get; init; } = "";
    public string RemovedText { get; init; } = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private ImageSource? thumbnail;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoading))] private bool failed;
    public bool IsLoading => Thumbnail == null && !Failed;
}

/// <summary>"Recently removed": people deleted from People, kept for a while (<see cref="PersonService.TrashRetentionDays"/>
/// days) so a mistaken removal can be undone. Their faces were never touched, so Restore brings everything back exactly.</summary>
public sealed partial class RecentlyRemovedViewModel(PersonRepository persons, PersonService personService, IPhotoThumbnailStore thumbs) : BusyViewModel
{
    public ObservableCollection<RemovedPersonItem> People { get; } = [];
    [ObservableProperty] private bool isEmpty = true;
    [ObservableProperty] private string subtitle = "";

    public async Task LoadAsync()
    {
        var list = await persons.GetDeletedSummariesAsync();
        People.Clear();
        var i = 0;
        foreach (var x in list)
        {
            i++;
            var days = x.DeletedAt is { } d ? Math.Max(0, (DateTime.UtcNow - d).Days) : 0;
            var left = Math.Max(0, PersonService.TrashRetentionDays - days);
            var item = new RemovedPersonItem
            {
                Id = x.Id, Title = x.IsNamed ? x.DisplayName! : $"Person {i}",
                CountText = x.PhotoCount == 1 ? "1 photo" : $"{x.PhotoCount} photos",
                RemovedText = days == 0 ? $"Removed today · kept {left} more {(left == 1 ? "day" : "days")}" : $"Removed {days} {(days == 1 ? "day" : "days")} ago · kept {left} more {(left == 1 ? "day" : "days")}"
            };
            var tp = x.RepresentativeFaceId is { } f ? thumbs.GetFaceThumbnailPath(f) : null;
            if (tp == null) item.Failed = true; else item.Thumbnail = ImageSource.FromFile(tp);
            People.Add(item);
        }
        IsEmpty = People.Count == 0;
        Subtitle = IsEmpty ? "" : $"Kept for {PersonService.TrashRetentionDays} days, then removed for good.";
    }

    [RelayCommand]
    private async Task RestoreAsync(RemovedPersonItem item)
    {
        await personService.RestorePersonAsync(item.Id);
        People.Remove(item);
        IsEmpty = People.Count == 0;
    }

    [RelayCommand]
    private async Task DeleteForeverAsync(RemovedPersonItem item)
    {
        var ok = await Shell.Current.AlertAsync("Remove for good",
            $"Permanently remove {item.Title}? This can't be undone.", "Remove for good", "Cancel");
        if (!ok) return;
        await personService.DeleteForeverAsync(item.Id);
        People.Remove(item);
        IsEmpty = People.Count == 0;
    }
}
