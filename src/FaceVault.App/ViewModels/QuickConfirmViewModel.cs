using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Services;

namespace FaceVault.App.ViewModels;

/// <summary>One named person and the faces the app matched to them but you haven't confirmed yet.</summary>
public sealed partial class QuickConfirmGroupItem : ObservableObject
{
    public required Guid PersonId { get; init; }
    public required string Name { get; init; }
    public ImageSource? Avatar { get; init; }
    public required ObservableCollection<LookalikeItem> Faces { get; init; }
    public string CountText => Faces.Count == 1 ? "1 face" : $"{Faces.Count} faces";
    [ObservableProperty] private string selectText = "";
    public IRelayCommand SelectAllCommand { get; }
    public QuickConfirmGroupItem(Action onChanged)
    {
        SelectAllCommand = new RelayCommand(() =>
        {
            var all = Faces.All(f => f.IsSelected);
            foreach (var f in Faces) f.IsSelected = !all;
            Refresh(); onChanged();
        });
    }
    public void Refresh() => SelectText = Faces.All(f => f.IsSelected) ? "Select none" : $"Select all {Faces.Count}";
}

/// <summary>"Confirm the obvious ones": matches the app made on its own, grouped by person, strong ones pre-ticked. One tap confirms the lot.</summary>
public sealed partial class QuickConfirmViewModel(QuickConfirmService quick, TaggingService tagging, IPhotoThumbnailStore thumbs) : ObservableObject
{
    private const int PreselectPercent = 80;
    public ObservableCollection<QuickConfirmGroupItem> Groups { get; } = [];
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private string headline = "";
    [ObservableProperty] private string confirmText = "";
    [ObservableProperty] private bool canConfirm;

    public async Task LoadAsync()
    {
        IsBusy = true; Groups.Clear();
        try
        {
            foreach (var g in await quick.GetPendingAsync())
            {
                var item = new QuickConfirmGroupItem(Update)
                {
                    PersonId = g.PersonId, Name = g.Name, Avatar = Thumb(g.RepresentativeFaceId),
                    Faces = new ObservableCollection<LookalikeItem>()
                };
                foreach (var f in g.Faces)
                    item.Faces.Add(new LookalikeItem(i => { i.IsSelected = !i.IsSelected; item.Refresh(); Update(); })
                        { FaceId = f.FaceId, PhotoId = f.PhotoId, Percent = f.Percent, IsSelected = f.Percent >= PreselectPercent, Thumbnail = Thumb(f.FaceId) });
                item.Refresh();
                Groups.Add(item);
            }
        }
        finally { IsBusy = false; }
        IsEmpty = Groups.Count == 0;
        var total = Groups.Sum(g => g.Faces.Count);
        Headline = IsEmpty ? "Nothing to confirm right now. New matches show up here after a scan."
            : $"{total} face{(total == 1 ? "" : "s")} look like people you've named. Strong matches are ticked - untick any that are wrong.";
        Update();
    }

    private ImageSource? Thumb(Guid? id) => id is { } f && thumbs.GetFaceThumbnailPath(f) is { } p ? ImageSource.FromFile(p) : null;

    private void Update()
    {
        var n = Groups.Sum(g => g.Faces.Count(f => f.IsSelected));
        CanConfirm = n > 0 && !IsBusy;
        ConfirmText = n == 0 ? "Tick the faces to confirm" : $"Confirm {n} face{(n == 1 ? "" : "s")}";
    }

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        IsBusy = true;
        try
        {
            foreach (var g in Groups)
                foreach (var f in g.Faces.Where(f => f.IsSelected).ToList()) await tagging.TagFaceAsync(f.FaceId, g.PersonId);
        }
        catch (FaceVault.Core.Services.PremiumRequiredException pre) { await FaceVault.App.Services.Paywall.OpenAsync(pre.Feature); }
        finally { IsBusy = false; }
        await LoadAsync();   // what's left (unticked ones) stays for later
    }
}
