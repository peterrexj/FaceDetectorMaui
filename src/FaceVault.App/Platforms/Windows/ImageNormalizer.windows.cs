using FaceVault.Core.Models;
using SkiaSharp;

namespace FaceVault.App.Services;

public static partial class ImageNormalizer
{
    public static partial Task<ImageData?> NormalizeAsync(Stream source, int maxLongEdge) => Task.Run<ImageData?>(() =>
    {
        using var ms = new MemoryStream();
        source.CopyTo(ms);
        ms.Position = 0;

        using var codec = SKCodec.Create(ms);
        if (codec == null) return null;
        var origin = codec.EncodedOrigin;
        using var decoded = SKBitmap.Decode(codec);
        if (decoded == null) return null;

        using var oriented = Orient(decoded, origin);
        var scale = (float)maxLongEdge / Math.Max(oriented.Width, oriented.Height);
        using var final = scale < 1f
            ? oriented.Resize(new SKImageInfo(Math.Max(1, (int)(oriented.Width * scale)), Math.Max(1, (int)(oriented.Height * scale))),
                              new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            : oriented.Copy();
        if (final == null) return null;

        using var image = SKImage.FromBitmap(final);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 88);
        return new ImageData { Jpeg = data.ToArray(), Width = final.Width, Height = final.Height };
    });

    /// <summary>Apply the EXIF orientation so every other stage sees an upright image.</summary>
    internal static SKBitmap Orient(SKBitmap src, SKEncodedOrigin origin)
    {
        var w = src.Width; var h = src.Height;
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default) return src.Copy();
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(swap ? h : w, swap ? w : h);
        using var canvas = new SKCanvas(result);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Translate(w, 0); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight: canvas.Translate(w, h); canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft: canvas.Translate(0, h); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop: canvas.Concat(new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1)); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(h, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Concat(new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1)); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, w); canvas.RotateDegrees(-90); break;
        }
        canvas.DrawBitmap(src, 0, 0);
        return result;
    }
}
