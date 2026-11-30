using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class ScanPage : ContentPage
{
    private readonly ScanViewModel _vm;
    public ScanPage(ScanViewModel vm) { InitializeComponent(); BindingContext = _vm = vm; }
    protected override async void OnAppearing()
    {
        base.OnAppearing(); Shell.SetTabBarIsVisible(this, true);
        if (Window != null) { Window.Activated -= OnActivated; Window.Activated += OnActivated; }   // re-check photo access after the user returns from Settings
        await _vm.RefreshAsync();
    }
    protected override void OnDisappearing() { base.OnDisappearing(); if (Window != null) Window.Activated -= OnActivated; }
    private async void OnActivated(object? sender, EventArgs e) => await _vm.RefreshAsync();
}
