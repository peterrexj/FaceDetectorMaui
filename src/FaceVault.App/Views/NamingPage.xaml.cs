using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

public partial class NamingPage : ContentPage
{
    private readonly NamingViewModel _vm;
    public NamingPage(NamingViewModel vm)
    {
        InitializeComponent(); BindingContext = _vm = vm;
        NameEntry.Keyboard = Keyboard.Create(KeyboardFlags.CapitalizeWord);   // capitalise names, no autocorrect
    }
    protected override async void OnAppearing() { base.OnAppearing(); await _vm.LoadAsync(); }
}
