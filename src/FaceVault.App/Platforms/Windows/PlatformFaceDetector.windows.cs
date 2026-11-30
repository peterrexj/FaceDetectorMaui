using FaceVault.Core.Models;

namespace FaceVault.App.Services;

/// <summary>Windows has no built-in landmark detector, so it uses the bundled SCRFD model (see <see cref="ScrfdFaceDetector"/>).</summary>
public sealed partial class PlatformFaceDetector
{
    private static readonly ScrfdFaceDetector Detector = new(ScrfdFaceDetector.LoadPackagedModel);

    public partial async Task<IReadOnlyList<DetectedFace>> DetectAsync(ImageData image, CancellationToken ct)
        => await Detector.DetectAsync(image, ct);
}
