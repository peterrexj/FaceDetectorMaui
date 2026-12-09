using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class FolderPickerPage : ContentPage
{
    private readonly FolderPickerViewModel _vm;
    public FolderPickerPage(FolderPickerViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }
    // Coming back from the system settings page doesn't re-open this page, so reload whenever the app returns to the foreground
    // (and a moment later: Android applies the new permission a beat after the app resumes).
    private Window? _win;
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _win = Window ?? Application.Current?.Windows.FirstOrDefault();
        if (_win != null) { _win.Activated -= OnActivated; _win.Resumed -= OnActivated; _win.Activated += OnActivated; _win.Resumed += OnActivated; }
        await _vm.LoadAsync();
    }
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (_win != null) { _win.Activated -= OnActivated; _win.Resumed -= OnActivated; }
    }
    private async void OnActivated(object? sender, EventArgs e)
    {
        await MainThread.InvokeOnMainThreadAsync(() => _vm.LoadAsync());
        if (!_vm.HasFolders) { await Task.Delay(1200); await MainThread.InvokeOnMainThreadAsync(() => _vm.LoadAsync()); }
    }
}
