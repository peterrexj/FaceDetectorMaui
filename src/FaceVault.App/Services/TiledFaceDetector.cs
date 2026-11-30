using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using SkiaSharp;

namespace FaceVault.App.Services;

/// <summary>
/// Group photos have small faces, and Vision / ML Kit are tuned for closer shots: on a wide photo they quietly skip
/// faces that are only a few percent of the image width. This wrapper runs the platform detector on the whole photo
/// (fast, best landmarks) and then — for large images — again on overlapping tiles, so a distant face fills a much
/// bigger share of the frame. Results are merged; faces cut by a tile edge are ignored (the neighbouring tile has them whole).
/// Small images (library scans) take the fast single-pass path.
/// </summary>
public sealed class TiledFaceDetector(PlatformFaceDetector inner) : IFaceDetector
{
    /// <summary>Images with a long edge below this skip tiling.</summary>
    public const int TileThresholdLongEdge = 1800;
    private const float EdgeMargin = 0.015f;   // a box within 1.5% of an interior tile edge is probably cut off

    public async Task<IReadOnlyList<DetectedFace>> DetectAsync(ImageData image, CancellationToken ct)
    {
        var all = (await inner.DetectAsync(image, ct)).ToList();
        if (Math.Max(image.Width, image.Height) < TileThresholdLongEdge) return all;
#if DEBUG
        Console.WriteLine($"[FV] full pass: {all.Count} face(s)");
        if (Environment.GetEnvironmentVariable("FACEVAULT_NOTILE") == "1") return all;
#endif

        using var bitmap = SKBitmap.Decode(image.Jpeg);
        if (bitmap == null) return all;
        var w = bitmap.Width; var h = bitmap.Height;
        var landscape = w >= h;

        // Tiles cover ~50% of the long edge and ~60% of the short edge, stepping so every region is whole in some tile.
        var xs = landscape ? new[] { 0f, 0.25f, 0.5f } : new[] { 0f, 0.4f };
        var ys = landscape ? new[] { 0f, 0.4f } : new[] { 0f, 0.25f, 0.5f };
        var tw = landscape ? 0.5f : 0.6f; var th = landscape ? 0.6f : 0.5f;

        foreach (var fy in ys)
            foreach (var fx in xs)
            {
                ct.ThrowIfCancellationRequested();
                var x0 = (int)(fx * w); var y0 = (int)(fy * h);
                var cw = Math.Min((int)(tw * w), w - x0); var ch = Math.Min((int)(th * h), h - y0);
                if (cw < 64 || ch < 64) continue;

                using var tile = new SKBitmap(cw, ch);
                if (!bitmap.ExtractSubset(tile, new SKRectI(x0, y0, x0 + cw, y0 + ch))) continue;
                using var img = SKImage.FromBitmap(tile);
                using var enc = img.Encode(SKEncodedImageFormat.Jpeg, 92);
                if (enc == null) continue;
                var tileData = new ImageData { Jpeg = enc.ToArray(), Width = cw, Height = ch };

                var interiorLeft = x0 > 0; var interiorTop = y0 > 0;
                var interiorRight = x0 + cw < w; var interiorBottom = y0 + ch < h;

                foreach (var d in await inner.DetectAsync(tileData, ct))
                {
                    var b = d.Bounds;
                    if ((interiorLeft && b.X < EdgeMargin) || (interiorTop && b.Y < EdgeMargin) ||
                        (interiorRight && b.X + b.Width > 1 - EdgeMargin) || (interiorBottom && b.Y + b.Height > 1 - EdgeMargin)) continue;

                    var mapped = Map(d, x0, y0, cw, ch, w, h);
                    if (all.Any(e => Duplicate(e.Bounds, mapped.Bounds))) continue;
                    all.Add(mapped);
                }
            }
#if DEBUG
        Console.WriteLine($"[FV] after tiles: {all.Count} face(s)");
#endif
        return all;
    }

    private static DetectedFace Map(DetectedFace d, int x0, int y0, int cw, int ch, int w, int h)
    {
        NormalizedPoint P(NormalizedPoint p) => new((x0 + p.X * cw) / w, (y0 + p.Y * ch) / h);
        return new DetectedFace
        {
            Bounds = new NormalizedRect((x0 + d.Bounds.X * cw) / w, (y0 + d.Bounds.Y * ch) / h, d.Bounds.Width * cw / w, d.Bounds.Height * ch / h).Clamp(),
            Roll = d.Roll, Yaw = d.Yaw, Confidence = d.Confidence,
            Landmarks = d.Landmarks == null ? null : new FaceLandmarks
            {
                LeftEye = P(d.Landmarks.LeftEye), RightEye = P(d.Landmarks.RightEye), Nose = P(d.Landmarks.Nose),
                MouthLeft = P(d.Landmarks.MouthLeft), MouthRight = P(d.Landmarks.MouthRight)
            }
        };
    }

    /// <summary>Same face seen twice (different tiles / the full pass): heavy overlap relative to the smaller box.</summary>
    private static bool Duplicate(NormalizedRect a, NormalizedRect b)
    {
        var ix = Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X));
        var iy = Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
        var inter = ix * iy;
        if (inter <= 0) return false;
        var small = Math.Min(a.Width * a.Height, b.Width * b.Height);
        var iou = inter / (a.Width * a.Height + b.Width * b.Height - inter);
        return inter / small > 0.5f || iou > 0.3f;
    }
}
