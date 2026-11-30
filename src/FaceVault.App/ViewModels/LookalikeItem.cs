using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FaceVault.App.ViewModels;

/// <summary>
/// A face shown as a tile (match ring + % + "View photo"). Tap toggles it into/out of the batch the user is about to confirm.
/// Carries its own commands so the same tile works on Deep match and Quick confirm.
/// </summary>
public sealed partial class LookalikeItem : ObservableObject
{
    public required Guid FaceId { get; init; }
    public required string PhotoId { get; init; }
    public ImageSource? Thumbnail { get; init; }
    public required int Percent { get; init; }
    public string PercentText => $"{Percent}%";
    [ObservableProperty] private bool isSelected;

    public IRelayCommand ToggleCommand { get; }
    public IAsyncRelayCommand OpenPhotoCommand { get; }

    public LookalikeItem(Action<LookalikeItem> onToggle)
    {
        ToggleCommand = new RelayCommand(() => onToggle(this));
        OpenPhotoCommand = new AsyncRelayCommand(() => Shell.Current.GoToAsync("photo",
            new Dictionary<string, object> { ["photoId"] = PhotoId, ["faceId"] = FaceId.ToString() }));
    }
}
