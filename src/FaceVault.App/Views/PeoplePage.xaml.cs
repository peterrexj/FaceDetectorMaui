using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class PeoplePage : ContentPage
{
    private readonly PeopleViewModel _vm;
    public PeoplePage(PeopleViewModel vm) { InitializeComponent(); BindingContext = _vm = vm; }
    protected override async void OnAppearing() { base.OnAppearing(); Shell.SetTabBarIsVisible(this, true); await _vm.LoadAsync(); }
}
