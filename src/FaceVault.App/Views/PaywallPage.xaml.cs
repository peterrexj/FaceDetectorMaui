using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class PaywallPage : ContentPage
{
    private readonly PaywallViewModel _vm;
    public PaywallPage(PaywallViewModel vm) { InitializeComponent(); BindingContext = _vm = vm; }
    protected override async void OnAppearing() { base.OnAppearing(); Shell.SetTabBarIsVisible(this, false); await _vm.LoadAsync(); }
}
