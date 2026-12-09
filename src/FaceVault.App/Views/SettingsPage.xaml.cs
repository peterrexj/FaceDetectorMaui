using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class SettingsPage : ContentPage
{
    private readonly SettingsViewModel _vm;
    public SettingsPage(SettingsViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }
    protected override async void OnAppearing() { base.OnAppearing(); Shell.SetTabBarIsVisible(this, true); await _vm.LoadAsync(); }
}
