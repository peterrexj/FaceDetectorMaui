using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class FolderPickerPage : ContentPage
{
    private readonly FolderPickerViewModel _vm;
    public FolderPickerPage(FolderPickerViewModel vm) { InitializeComponent(); BindingContext = _vm = vm; }
    protected override async void OnNavigatedTo(NavigatedToEventArgs args) { base.OnNavigatedTo(args); await _vm.LoadAsync(); }

    // Coming back from the system settings page (after changing photo access) doesn't re-open this page, so reload when the app is brought forward.
    protected override void OnAppearing() { base.OnAppearing(); if (Window != null) Window.Activated += OnActivated; }
    protected override void OnDisappearing() { base.OnDisappearing(); if (Window != null) Window.Activated -= OnActivated; }
    private async void OnActivated(object? sender, EventArgs e) => await _vm.LoadAsync();
}
