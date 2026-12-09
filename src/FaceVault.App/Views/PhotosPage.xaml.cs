using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class PhotosPage : ContentPage
{
    private readonly PhotosViewModel _vm;
    public PhotosPage(PhotosViewModel vm)
    {
        InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this);
        BindingContext = _vm = vm;
        _vm.JumpRequested += group =>
        {
            try { var gi = _vm.ContinuousGroups.IndexOf(group); if (gi >= 0) ContinuousList.ScrollTo(-1, gi, ScrollToPosition.Start, true); } catch { }
        };
    }
    protected override async void OnAppearing() { base.OnAppearing(); Shell.SetTabBarIsVisible(this, true); _vm.TakeInterrupted(); await _vm.LoadAsync(); }
    protected override void OnDisappearing() { _vm.CancelLoading(); base.OnDisappearing(); }
}
