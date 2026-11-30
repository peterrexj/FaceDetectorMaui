using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class UnsortedFacesPage : ContentPage
{
    private readonly UnsortedFacesViewModel _vm;
    public UnsortedFacesPage(UnsortedFacesViewModel vm) { InitializeComponent(); BindingContext = _vm = vm; }
    protected override async void OnAppearing() { base.OnAppearing(); await _vm.LoadAsync(); }
}
