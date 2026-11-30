using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class PhotosPage : ContentPage
{
    private readonly PhotosViewModel _vm;
    public PhotosPage(PhotosViewModel vm) { InitializeComponent(); BindingContext = _vm = vm; }
    protected override async void OnAppearing() { base.OnAppearing(); Shell.SetTabBarIsVisible(this, true); await _vm.LoadAsync(); }
}
