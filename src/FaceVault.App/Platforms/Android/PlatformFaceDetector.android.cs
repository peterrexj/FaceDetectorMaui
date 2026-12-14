using Android.Gms.Extensions;
using Android.Graphics;
using FaceVault.Core.Models;
using Xamarin.Google.MLKit.Vision.Common;
using Xamarin.Google.MLKit.Vision.Face;

namespace FaceVault.App.Services;

public sealed partial class PlatformFaceDetector
{
    private static readonly Lazy<Func<InputImage, Android.Gms.Tasks.Task>> Detector = new(() =>
    {
        var options = new FaceDetectorOptions.Builder()
            .SetPerformanceMode(FaceDetectorOptions.PerformanceModeAccurate)
            .SetLandmarkMode(FaceDetectorOptions.LandmarkModeAll)
            .SetClassificationMode(FaceDetectorOptions.ClassificationModeNone)
            .SetMinFaceSize(0.02f)   // tiles + a larger source image make small group-photo faces findable; 0.04 skipped them
            .Build();
        var client = FaceDetection.GetClient(options);   // one long-lived client; ML Kit loads its model once
        return img => client.Process(img);
    });

    public partial async Task<IReadOnlyList<DetectedFace>> DetectAsync(ImageData image, CancellationToken ct)
    {
        using var bmp = await BitmapFactory.DecodeByteArrayAsync(image.Jpeg, 0, image.Jpeg.Length);
        if (bmp == null) return [];
        using var input = InputImage.FromBitmap(bmp, 0);
        var result = await Detector.Value(input).AsAsync<Java.Util.IList>();   // List<Face>
        var w = (float)bmp.Width; var h = (float)bmp.Height;
        var faces = new List<DetectedFace>();
        if (result == null) return faces;
        for (var i = 0; i < result.Size(); i++)
        {
            if (result.Get(i) is not Face f) continue;
            var b = f.BoundingBox!;
            NormalizedPoint? P(int type) => f.GetLandmark(type) is { Position: { } pos } ? new NormalizedPoint(pos.X / w, pos.Y / h) : null;
            faces.Add(new DetectedFace
            {
                Bounds = new NormalizedRect(b.Left / w, b.Top / h, b.Width() / w, b.Height() / h).Clamp(),
                Yaw = f.HeadEulerAngleY, Roll = f.HeadEulerAngleZ, Confidence = 1f,
                Landmarks = BuildLandmarks(P(FaceLandmark.LeftEye), P(FaceLandmark.RightEye), P(FaceLandmark.NoseBase),
                                           P(FaceLandmark.MouthLeft), P(FaceLandmark.MouthRight))
            });
        }
        return faces;
    }
}
