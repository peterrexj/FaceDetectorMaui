using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class MergeReviewPage : ContentPage
{
    private readonly MergeReviewViewModel _vm;
    public MergeReviewPage(MergeReviewViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }
    protected override async void OnAppearing() { base.OnAppearing(); await _vm.LoadAsync(); }
}
