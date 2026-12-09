using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class CleanupPeoplePage : ContentPage
{
    private readonly CleanupPeopleViewModel _vm;
    public CleanupPeoplePage(CleanupPeopleViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }
    protected override async void OnAppearing() { base.OnAppearing(); _vm.TakeInterrupted(); await _vm.LoadAsync(); }
    protected override void OnDisappearing() { _vm.CancelLoading(); base.OnDisappearing(); }
}
