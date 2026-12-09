using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

[QueryProperty(nameof(PersonId), "personId")]
public partial class PersonMatchesPage : ContentPage
{
    private readonly PersonMatchesViewModel _vm;
    public string PersonId { get; set; } = "";
    public PersonMatchesPage(PersonMatchesViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (Guid.TryParse(PersonId, out var id)) await _vm.LoadAsync(id);
    }
    protected override async void OnAppearing() { base.OnAppearing(); if (_vm.TakeInterrupted() && Guid.TryParse(PersonId, out var id)) await _vm.LoadAsync(id); }
    protected override void OnDisappearing() { _vm.CancelLoading(); base.OnDisappearing(); }
}
