using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.App.Services;

/// <summary>Cross-platform shell around MediaStore (Android) / PhotoKit (iOS). Native parts live under Platforms/.</summary>
public sealed partial class PlatformPhotoLibrary : IPhotoLibrary
{
#if WINDOWS
    // Desktop apps read the Pictures folder directly; there is no photo-permission prompt.
    public Task<PhotoPermissionResult> RequestPermissionAsync() => Task.FromResult(PhotoPermissionResult.Granted);
    public Task<PhotoPermissionResult> CheckPermissionAsync() => Task.FromResult(PhotoPermissionResult.Granted);
#else
    public async Task<PhotoPermissionResult> RequestPermissionAsync()
    {
        var status = await MainThread.InvokeOnMainThreadAsync(() => Permissions.RequestAsync<Permissions.Photos>());
        return Map(status);
    }

    public async Task<PhotoPermissionResult> CheckPermissionAsync()
    {
        var status = await MainThread.InvokeOnMainThreadAsync(() => Permissions.CheckStatusAsync<Permissions.Photos>());
#if ANDROID
        // Android 14+: "Select photos" grants only READ_MEDIA_VISUAL_USER_SELECTED; the app then sees just those photos.
        if (IsPartialAccess()) return PhotoPermissionResult.Limited;
#endif
        return Map(status);
    }
#endif

#if !WINDOWS
    private static PhotoPermissionResult Map(PermissionStatus s) => s switch
    {
        PermissionStatus.Granted => PhotoPermissionResult.Granted,
        PermissionStatus.Limited => PhotoPermissionResult.Limited,
        _ => PhotoPermissionResult.Denied
    };
#endif

    public IReadOnlyCollection<string>? FolderFilter { get; set; }
    public partial Task<IReadOnlyList<PhotoFolder>> GetFoldersAsync(CancellationToken ct = default);
    public partial Task<IReadOnlyList<string>> GetPhotoIdsInFolderAsync(string folderId, CancellationToken ct = default);
    public partial IAsyncEnumerable<DevicePhoto> GetPhotosAsync(CancellationToken ct = default);
    public partial Task<ImageData?> OpenPhotoAsync(string photoId, int maxLongEdge, CancellationToken ct = default);
}

/// <summary>Native face detection (ML Kit / Vision) → canonical normalised DetectedFace. No platform types leak out.</summary>
public sealed partial class PlatformFaceDetector : IFaceDetector
{
    public partial Task<IReadOnlyList<DetectedFace>> DetectAsync(ImageData image, CancellationToken ct = default);

    /// <summary>Order the five points consistently regardless of whether the SDK's "left" is the subject's or the image's.</summary>
    internal static FaceLandmarks? BuildLandmarks(
        NormalizedPoint? eyeA, NormalizedPoint? eyeB, NormalizedPoint? nose, NormalizedPoint? mouthA, NormalizedPoint? mouthB)
    {
        if (eyeA is not { } ea || eyeB is not { } eb || nose is not { } n || mouthA is not { } ma || mouthB is not { } mb) return null;
        var (le, re) = ea.X <= eb.X ? (ea, eb) : (eb, ea);
        var (ml, mr) = ma.X <= mb.X ? (ma, mb) : (mb, ma);
        return new FaceLandmarks { LeftEye = le, RightEye = re, Nose = n, MouthLeft = ml, MouthRight = mr };
    }
}
