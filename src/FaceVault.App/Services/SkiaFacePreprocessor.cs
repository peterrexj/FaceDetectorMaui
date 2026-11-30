using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using SkiaSharp;

namespace FaceVault.App.Services;

/// <summary>
/// ArcFace-style preprocessing: 5-point similarity alignment to the canonical 112×112 template
/// (falls back to an expanded square crop when landmarks are missing), RGB, (x-127.5)/127.5, NCHW.
/// </summary>
public sealed class SkiaFacePreprocessor : IFacePreprocessor
{
    public int InputWidth => 112;
    public int InputHeight => 112;

    // Canonical ArcFace template for 112×112 (left eye, right eye, nose, left mouth, right mouth).
    private static readonly (float X, float Y)[] Template =
        [(38.2946f, 51.6963f), (73.5318f, 51.5014f), (56.0252f, 71.7366f), (41.5493f, 92.3655f), (70.7299f, 92.2041f)];

    public FaceCrop Prepare(ImageData source, DetectedFace face)
    {
        using var bmp = SKBitmap.Decode(source.Jpeg) ?? throw new InvalidOperationException("Image decode failed.");
        using var aligned = Align(bmp, face, out var wasAligned);
        var sharp = Sharpness(aligned);
#if DEBUG
        if (Environment.GetEnvironmentVariable("FACEVAULT_DUMP") is { Length: > 0 } dump)
        {
            using var img = SKImage.FromBitmap(aligned);
            File.WriteAllBytes(Path.Combine(dump, $"crop-{DateTime.Now.Ticks}-{(wasAligned ? "aligned" : "box")}.png"), img.Encode(SKEncodedImageFormat.Png, 100).ToArray());
        }
#endif
        return new FaceCrop
        {
            Tensor = ToTensor(aligned), Width = InputWidth, Height = InputHeight, Sharpness = sharp,
            ThumbnailJpeg = CropThumbnail(bmp, face.Bounds, 160), WasAligned = wasAligned
        };
    }

    public byte[]? CreateThumbnail(ImageData source, NormalizedRect bounds, int size)
    {
        using var bmp = SKBitmap.Decode(source.Jpeg);
        return bmp == null ? null : CropThumbnail(bmp, bounds, size);
    }

    private SKBitmap Align(SKBitmap src, DetectedFace face, out bool aligned)
    {
        var target = new SKBitmap(InputWidth, InputHeight, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.Black);
        using var paint = new SKPaint { IsAntialias = true };
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);

        // Prefer detector landmarks, but only if geometrically plausible; otherwise synthesise from the box so
        // every face still lands in roughly the canonical pose (a loose crop wrecks embedding quality).
        var lm = face.Landmarks is { } real && Plausible(real, face.Bounds) ? real : Synthesize(face.Bounds);
        aligned = face.Landmarks != null && ReferenceEquals(lm, face.Landmarks);
        if (!TryEstimate(lm, src.Width, src.Height, out var m)) m = SKMatrix.Identity;
        canvas.SetMatrix(m);
        canvas.DrawBitmap(src, 0, 0, sampling, paint);
        return target;
    }

    /// <summary>Eyes ~0.3–0.7 of the box wide, level-ish, above the nose, nose above the mouth.</summary>
    internal static bool Plausible(FaceLandmarks l, NormalizedRect box)
    {
        if (box.Width <= 0 || box.Height <= 0) return false;
        var eyeDx = (l.RightEye.X - l.LeftEye.X) / box.Width;
        var eyeDy = (l.RightEye.Y - l.LeftEye.Y) / box.Height;
        var eyeMidY = (l.LeftEye.Y + l.RightEye.Y) / 2;
        var mouthMidY = (l.MouthLeft.Y + l.MouthRight.Y) / 2;
        var mouthDx = (l.MouthRight.X - l.MouthLeft.X) / box.Width;
        return eyeDx is > 0.28f and < 0.8f && Math.Abs(eyeDy) < 0.35f && eyeMidY < l.Nose.Y && l.Nose.Y < mouthMidY
               && mouthDx is > 0.2f and < 0.8f
               && l.Nose.X > box.X && l.Nose.X < box.Right && eyeMidY > box.Y && mouthMidY < box.Bottom + box.Height * 0.15f;
    }

    /// <summary>Average-face landmark layout inside a detector box (eyes ≈38% down, nose ≈58%, mouth ≈78%).</summary>
    internal static FaceLandmarks Synthesize(NormalizedRect b)
    {
        var cx = b.X + b.Width / 2;
        NormalizedPoint P(float fx, float fy) => new(cx + fx * b.Width, b.Y + fy * b.Height);
        return new FaceLandmarks
        {
            LeftEye = P(-0.22f, 0.38f), RightEye = P(0.22f, 0.38f), Nose = P(0f, 0.58f),
            MouthLeft = P(-0.17f, 0.78f), MouthRight = P(0.17f, 0.78f)
        };
    }

    /// <summary>Least-squares similarity transform (scale+rotation+translation) from detected points to the template.</summary>
    private static bool TryEstimate(FaceLandmarks lm, int w, int h, out SKMatrix matrix)
    {
        (float X, float Y)[] src =
        [
            (lm.LeftEye.X * w, lm.LeftEye.Y * h), (lm.RightEye.X * w, lm.RightEye.Y * h), (lm.Nose.X * w, lm.Nose.Y * h),
            (lm.MouthLeft.X * w, lm.MouthLeft.Y * h), (lm.MouthRight.X * w, lm.MouthRight.Y * h)
        ];
        matrix = SKMatrix.Identity;
        double msx = src.Average(p => p.X), msy = src.Average(p => p.Y);
        double mdx = Template.Average(p => p.X), mdy = Template.Average(p => p.Y);
        double num1 = 0, num2 = 0, den = 0;
        for (var i = 0; i < 5; i++)
        {
            double sx = src[i].X - msx, sy = src[i].Y - msy, dx = Template[i].X - mdx, dy = Template[i].Y - mdy;
            num1 += sx * dx + sy * dy; num2 += sx * dy - sy * dx; den += sx * sx + sy * sy;
        }
        if (den < 1e-6) return false;
        var a = num1 / den; var b = num2 / den;
        if (Math.Sqrt(a * a + b * b) < 1e-4) return false;
        var tx = mdx - (a * msx - b * msy); var ty = mdy - (b * msx + a * msy);
        matrix = new SKMatrix((float)a, (float)-b, (float)tx, (float)b, (float)a, (float)ty, 0, 0, 1);
        return true;
    }

    private static SKRect SquareRect(NormalizedRect b, int w, int h, float expand)
    {
        var cx = (b.X + b.Width / 2) * w; var cy = (b.Y + b.Height / 2) * h;
        var side = Math.Max(b.Width * w, b.Height * h) * expand;
        var r = new SKRect(cx - side / 2, cy - side / 2, cx + side / 2, cy + side / 2);
        r.Intersect(new SKRect(0, 0, w, h));   // clip; keeps scale honest at the image edge
        return r;
    }

    private static float[] ToTensor(SKBitmap bmp)
    {
        var w = bmp.Width; var h = bmp.Height;
        var data = new float[3 * w * h];
        var px = bmp.Pixels;
        var plane = w * h;
        for (var i = 0; i < px.Length; i++)
        {
            data[i] = (px[i].Red - 127.5f) / 127.5f;
            data[plane + i] = (px[i].Green - 127.5f) / 127.5f;
            data[2 * plane + i] = (px[i].Blue - 127.5f) / 127.5f;
        }
        return data;
    }

    /// <summary>Variance of the Laplacian on luma, squashed to 0..1.</summary>
    private static float Sharpness(SKBitmap bmp)
    {
        var w = bmp.Width; var h = bmp.Height; var px = bmp.Pixels;
        var g = new float[w * h];
        for (var i = 0; i < g.Length; i++) g[i] = 0.299f * px[i].Red + 0.587f * px[i].Green + 0.114f * px[i].Blue;
        double sum = 0, sum2 = 0; var n = 0;
        for (var y = 1; y < h - 1; y++)
            for (var x = 1; x < w - 1; x++)
            {
                var l = g[(y - 1) * w + x] + g[(y + 1) * w + x] + g[y * w + x - 1] + g[y * w + x + 1] - 4 * g[y * w + x];
                sum += l; sum2 += l * l; n++;
            }
        var mean = sum / n; var variance = sum2 / n - mean * mean;
        return (float)Math.Clamp(variance / 300.0, 0, 1);
    }

    private static byte[]? CropThumbnail(SKBitmap src, NormalizedRect bounds, int size)
    {
        var r = SquareRect(bounds, src.Width, src.Height, 1.35f);
        if (r.Width < 2 || r.Height < 2) return null;
        using var target = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.Black);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawBitmap(src, r, new SKRect(0, 0, size, size), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        using var img = SKImage.FromBitmap(target);
        return img.Encode(SKEncodedImageFormat.Jpeg, 82).ToArray();
    }
}
