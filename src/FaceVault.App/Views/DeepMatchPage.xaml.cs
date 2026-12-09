using FaceVault.App.Controls;
using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

[QueryProperty(nameof(PhotoId), "photoId")]
[QueryProperty(nameof(FaceId), "faceId")]
[QueryProperty(nameof(PersonId), "personId")]
public partial class DeepMatchPage : ContentPage
{
    private readonly DeepMatchViewModel _vm;
    public string PhotoId { get; set; } = "";
    public string FaceId { get; set; } = "";
    /// <summary>Optional: arrive with this (already named) person selected.</summary>
    public string PersonId { get; set; } = "";

    public DeepMatchPage(DeepMatchViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (!string.IsNullOrEmpty(PhotoId) && Guid.TryParse(FaceId, out var face))
            await _vm.LoadAsync(PhotoId, face, Guid.TryParse(PersonId, out var pid) ? pid : null);
    }

    protected override void OnAppearing() { base.OnAppearing(); LayoutState.Current.Changed += Place; Place(); }
    protected override void OnDisappearing() { LayoutState.Current.Changed -= Place; base.OnDisappearing(); }

    /// <summary>Wide: "who is this" (face, candidates, name) sits in the left column above the confirm button.
    /// Narrow: it's the top of the scroll. The same views are moved, never duplicated.</summary>
    private void Place()
    {
        if (LayoutState.Current.IsWide)
        {
            if (WhoPanel.Parent == SideStack) return;
            HeaderHost.Children.Remove(WhoPanel);
            SideStack.Children.Add(WhoPanel);
        }
        else
        {
            if (WhoPanel.Parent == HeaderHost) return;
            SideStack.Children.Remove(WhoPanel);
            HeaderHost.Children.Insert(0, WhoPanel);
        }
    }
}
