using CoreGraphics;
using FaceVault.Core.Models;
using Foundation;
using UIKit;
using Vision;

namespace FaceVault.App.Services;

public sealed partial class PlatformFaceDetector
{
    public partial Task<IReadOnlyList<DetectedFace>> DetectAsync(ImageData image, CancellationToken ct) => Task.Run<IReadOnlyList<DetectedFace>>(() =>
    {
        using var data = NSData.FromArray(image.Jpeg);
        using var ui = UIImage.LoadFromData(data);
        var cg = ui?.CGImage;
        if (cg == null) return [];

        // Simulators (and some devices under load) can't build a GPU/ANE inference context; fall back to CPU.
        var cpuFirst = ObjCRuntime.Runtime.Arch == ObjCRuntime.Arch.SIMULATOR;
        var request = Run(cg, cpuFirst) ?? (cpuFirst ? null : Run(cg, true));
        if (request == null) return [];

        var faces = new List<DetectedFace>();
        foreach (var obs in request.GetResults<VNFaceObservation>() ?? [])
        {
            // Vision: normalised, origin bottom-left → canonical top-left.
            var b = obs.BoundingBox;
            var rect = new NormalizedRect((float)b.X, (float)(1 - b.Y - b.Height), (float)b.Width, (float)b.Height).Clamp();
            faces.Add(new DetectedFace
            {
                Bounds = rect, Confidence = obs.Confidence,
                Yaw = obs.Yaw == null ? null : (float)((double)obs.Yaw.Value * 180 / Math.PI),
                Roll = obs.Roll == null ? null : (float)((double)obs.Roll.Value * 180 / Math.PI),
                Landmarks = Landmarks(obs, cg)
            });
        }
        return faces;
    }, ct);

    private static VNDetectFaceLandmarksRequest? Run(CGImage cg, bool cpuOnly)
    {
        var request = new VNDetectFaceLandmarksRequest((_, _) => { });
#pragma warning disable CA1422 // UsesCpuOnly is the only switch available across the iOS versions we support
        if (cpuOnly) request.UsesCpuOnly = true;
#pragma warning restore CA1422
        using var handler = new VNImageRequestHandler(cg, new VNImageOptions());
        var ok = handler.Perform([request], out var error);
        if (ok && error == null) return request;
        Console.WriteLine($"[FV] Vision failed (cpuOnly={cpuOnly}): {error?.LocalizedDescription}");
        request.Dispose();
        return null;
    }

    private static FaceLandmarks? Landmarks(VNFaceObservation obs, CGImage image)
    {
        var lm = obs.Landmarks;
        if (lm?.LeftEye == null || lm.RightEye == null || lm.Nose == null || lm.OuterLips == null) return null;
        var size = new CGSize(image.Width, image.Height);
        // Points in image pixels, origin bottom-left → canonical normalised top-left.
        NormalizedPoint[] Pts(VNFaceLandmarkRegion2D r) =>
            r.GetPointsInImage(size).Select(p => new NormalizedPoint((float)(p.X / size.Width), (float)(1 - p.Y / size.Height))).ToArray();
        NormalizedPoint Avg(NormalizedPoint[] pts) => new(pts.Average(p => p.X), pts.Average(p => p.Y));
        var le = Pts(lm.LeftEye); var re = Pts(lm.RightEye); var nose = Pts(lm.Nose); var lips = Pts(lm.OuterLips);
        if (le.Length == 0 || re.Length == 0 || nose.Length == 0 || lips.Length == 0) return null;
        // Mouth corners = leftmost / rightmost points of the outer lips.
        var corner1 = lips.OrderBy(p => p.X).First();
        var corner2 = lips.OrderBy(p => p.X).Last();
#if DEBUG
        Console.WriteLine($"[FV] img={image.Width}x{image.Height} allPts={lm.AllPoints?.PointCount} leftEyeN={le.Length} L=[{string.Join(" ", le.Select(p => $"{p.X:0.000},{p.Y:0.000}"))}] R=[{string.Join(" ", re.Select(p => $"{p.X:0.000},{p.Y:0.000}"))}] lips=[{string.Join(" ", lips.Select(p => $"{p.X:0.000},{p.Y:0.000}"))}]");
        Console.WriteLine($"[FV] eyes={Avg(le)} {Avg(re)} nose={Avg(nose)} mouth={corner1} {corner2}");
#endif
        return BuildLandmarks(Avg(le), Avg(re), Avg(nose), corner1, corner2);
    }
}
