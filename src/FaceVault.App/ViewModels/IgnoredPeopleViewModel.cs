using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

/// <summary>People you stopped tracking. "Track again" puts them back in People and in every suggestion.</summary>
public sealed partial class IgnoredPeopleViewModel(PersonRepository persons, PersonService personService, IPhotoThumbnailStore thumbs) : ObservableObject
{
    public ObservableCollection<PersonItem> People { get; } = [];
    [ObservableProperty] private bool isEmpty = true;

    public async Task LoadAsync()
    {
        var list = (await persons.GetSummariesAsync(ignored: true)).Where(x => x.FaceCount > 0).ToList();
        People.Clear();
        var i = 0;
        foreach (var x in list)
        {
            i++;
            var item = new PersonItem
            {
                Id = x.Id, IsNamed = x.IsNamed, FaceId = x.RepresentativeFaceId,
                Title = x.IsNamed ? x.DisplayName! : $"Person {i}",
                CountText = x.PhotoCount == 1 ? "1 photo" : $"{x.PhotoCount} photos"
            };
            var tp = x.RepresentativeFaceId is { } f ? thumbs.GetFaceThumbnailPath(f) : null;
            if (tp == null) item.Failed = true; else item.Thumbnail = ImageSource.FromFile(tp);
            People.Add(item);
        }
        IsEmpty = People.Count == 0;
    }

    [RelayCommand]
    private async Task TrackAgainAsync(PersonItem item)
    {
        await personService.SetIgnoredAsync([item.Id], false);
        People.Remove(item);
        IsEmpty = People.Count == 0;
    }
}
