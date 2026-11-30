using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

[QueryProperty(nameof(PersonId), "personId")]
public partial class PersonPage : ContentPage
{
    private readonly PersonViewModel _vm;
    public string PersonId { get; set; } = "";
    public PersonPage(PersonViewModel vm) { InitializeComponent(); BindingContext = _vm = vm; }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (Guid.TryParse(PersonId, out var id)) await _vm.LoadAsync(id);
    }
}
