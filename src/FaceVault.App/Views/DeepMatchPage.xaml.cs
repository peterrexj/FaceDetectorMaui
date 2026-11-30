using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

[QueryProperty(nameof(PhotoId), "photoId")]
[QueryProperty(nameof(FaceId), "faceId")]
[QueryProperty(nameof(PersonId), "personId")]
public partial class DeepMatchPage : ContentPage
{
    private readonly DeepMatchViewModel _vm;
    public string PhotoId { get; set; } = "";
    public string FaceId { get; set; } = "";
    /// <summary>Optional: arrive with this (already named) person selected.</summary>
    public string PersonId { get; set; } = "";

    public DeepMatchPage(DeepMatchViewModel vm) { InitializeComponent(); BindingContext = _vm = vm; }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        if (!string.IsNullOrEmpty(PhotoId) && Guid.TryParse(FaceId, out var face))
            await _vm.LoadAsync(PhotoId, face, Guid.TryParse(PersonId, out var pid) ? pid : null);
    }
}
