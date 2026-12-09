using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class IgnoredPeoplePage : ContentPage
{
    private readonly IgnoredPeopleViewModel _vm;
    public IgnoredPeoplePage(IgnoredPeopleViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }
    protected override async void OnNavigatedTo(NavigatedToEventArgs args) { base.OnNavigatedTo(args); await _vm.LoadAsync(); }
}
