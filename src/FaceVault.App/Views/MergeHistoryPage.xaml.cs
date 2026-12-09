using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class MergeHistoryPage : ContentPage
{
    private readonly MergeHistoryViewModel _vm;
    public MergeHistoryPage(MergeHistoryViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }
    protected override async void OnNavigatedTo(NavigatedToEventArgs args) { base.OnNavigatedTo(args); await _vm.LoadAsync(); }
}
