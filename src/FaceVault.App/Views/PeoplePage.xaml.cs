using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class PeoplePage : ContentPage
{
    private readonly PeopleViewModel _vm;
    public PeoplePage(PeopleViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }
    protected override async void OnAppearing() { base.OnAppearing(); Shell.SetTabBarIsVisible(this, true); _vm.TakeInterrupted(); await _vm.LoadIfChangedAsync(); }
    protected override void OnDisappearing() { _vm.CancelLoading(); _vm.CancelBackgroundWork(); base.OnDisappearing(); }
}
