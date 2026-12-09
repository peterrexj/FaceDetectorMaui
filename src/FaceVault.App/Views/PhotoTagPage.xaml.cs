using FaceVault.App.ViewModels;

namespace FaceVault.App.Views;

[QueryProperty(nameof(PhotoId), "photoId")]
[QueryProperty(nameof(FaceId), "faceId")]
[QueryProperty(nameof(ViewOnly), "viewOnly")]
public partial class PhotoTagPage : ContentPage
{
    private readonly PhotoTagViewModel _vm;
    public string PhotoId { get; set; } = "";
    /// <summary>Optional: open with this face already selected (e.g. from "Not grouped yet").</summary>
    public string FaceId { get; set; } = "";
    /// <summary>"1": just show the photo (e.g. from a person's gallery); the Tag faces switch turns tagging on.</summary>
    public string ViewOnly { get; set; } = "";

    public PhotoTagPage(PhotoTagViewModel vm)
    {
        InitializeComponent(); FaceVault.App.Controls.BusyOverlay.Attach(this);
        BindingContext = _vm = vm;
        NameEntry.Keyboard = Keyboard.Create(KeyboardFlags.CapitalizeWord);   // names: capitalise, but no autocorrect ("TJ" → "The")
        _vm.OverlayChanged += (faces, aspect, sel) =>
        {
            Overlay.Set(faces, aspect, sel);
            // Keep the face strip following the selection, so auto-advance never leaves the current face off-screen.
            var item = _vm.Faces.FirstOrDefault(f => f.FaceId == sel);
            if (item != null) Dispatcher.Dispatch(() => { try { FaceStrip.ScrollTo(item, position: ScrollToPosition.Center, animate: true); } catch { } });
        };
        Overlay.FaceTapped += (_, id) => _vm.SelectById(id);
    }

    protected override async void OnNavigatedTo(NavigatedToEventArgs args)
    {
        base.OnNavigatedTo(args);
        _vm.FocusFaceId = Guid.TryParse(FaceId, out var fid) ? fid : null;
        if (!string.IsNullOrEmpty(PhotoId) && _vm.PhotoId != PhotoId)
        {
            _vm.TagMode = ViewOnly != "1" || _vm.FocusFaceId != null;
            await _vm.LoadAsync(PhotoId);
            // The strip isn't laid out until the faces are bound, so the scroll done during load can miss: repeat it now.
            await Task.Delay(350);
            if (_vm.Selected != null) try { FaceStrip.ScrollTo(_vm.Selected, position: ScrollToPosition.Center, animate: false); } catch { }
        }
        else if (_vm.FocusFaceId is { } f) { _vm.SelectById(f); _vm.FocusFaceId = null; }
        else if (!string.IsNullOrEmpty(PhotoId)) await _vm.RefreshAsync();   // back from Deep match: pick up any names given there
    }
}
