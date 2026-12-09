using FaceVault.App.Controls;
using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

[QueryProperty(nameof(PersonId), "personId")]
public partial class PersonPage : ContentPage
{
    private readonly PersonViewModel _vm;
    public string PersonId { get; set; } = "";
    public PersonPage(PersonViewModel vm) { InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this); BindingContext = _vm = vm; }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (Guid.TryParse(PersonId, out var id)) await _vm.LoadAsync(id);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing(); LayoutState.Current.Changed += Place; Place();
        if (_vm.TakeInterrupted() && Guid.TryParse(PersonId, out var id)) await _vm.LoadAsync(id);
    }
    protected override void OnDisappearing() { _vm.CancelLoading(); LayoutState.Current.Changed -= Place; base.OnDisappearing(); }

    /// <summary>Wide: the details and actions sit in the left side panel. Narrow: they scroll with the photos, as header and footer.
    /// The same views are moved rather than duplicated, so there's only ever one name entry, one review list, etc.</summary>
    private void Place()
    {
        if (LayoutState.Current.IsWide)
        {
            if (Details.Parent == SideStack) return;
            HeaderHost.Children.Remove(Details); FooterHost.Children.Remove(FooterActions);
            SideStack.Children.Add(Details); SideStack.Children.Add(FooterActions);
        }
        else
        {
            if (Details.Parent == HeaderHost) return;
            SideStack.Children.Remove(Details); SideStack.Children.Remove(FooterActions);
            HeaderHost.Children.Insert(0, Details); FooterHost.Children.Add(FooterActions);
        }
    }
}
