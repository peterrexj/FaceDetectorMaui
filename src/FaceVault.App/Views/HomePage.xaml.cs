using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class HomePage : ContentPage
{
    private readonly HomeViewModel _vm;
    public HomePage(HomeViewModel vm) { InitializeComponent(); BindingContext = _vm = vm; }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        Shell.SetTabBarIsVisible(this, true);
        _vm.TakeInterrupted();
        await _vm.LoadAsync();
    }

    protected override void OnDisappearing() { _vm.CancelLoading(); base.OnDisappearing(); }
}
