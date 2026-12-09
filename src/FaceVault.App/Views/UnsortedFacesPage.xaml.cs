using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

[QueryProperty(nameof(PersonId), "personId")]
public partial class UnsortedFacesPage : ContentPage
{
    private readonly UnsortedFacesViewModel _vm;
    /// <summary>Set when opened from a person's workspace: the page then lets you tick faces to add to that person.</summary>
    public string PersonId { get; set; } = "";
    public UnsortedFacesPage(UnsortedFacesViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }
    protected override async void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        await _vm.LoadAsync(Guid.TryParse(PersonId, out var id) ? id : null);
    }
    protected override async void OnAppearing() { base.OnAppearing(); if (_vm.TakeInterrupted()) await _vm.ReloadAsync(); }
    protected override void OnDisappearing() { _vm.CancelLoading(); base.OnDisappearing(); }
}
