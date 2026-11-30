using CoreGraphics;
using FaceVault.Core.Models;
using Foundation;
using ImageIO;
using UIKit;

namespace FaceVault.App.Services;

public static partial class ImageNormalizer
{
    public static partial Task<ImageData?> NormalizeAsync(Stream source, int maxLongEdge) => Task.Run<ImageData?>(() =>
    {
        using var data = NSData.FromStream(source);
        if (data == null) return null;
        using var src = CGImageSource.FromData(data);
        if (src == null) return null;

        var props = src.GetProperties(0);
        var longEdge = Math.Max(props?.PixelWidth ?? 0, props?.PixelHeight ?? 0);
        var max = longEdge > 0 ? Math.Min(maxLongEdge, longEdge) : maxLongEdge;   // never upscale

        var opts = new CGImageThumbnailOptions
        {
            CreateThumbnailFromImageAlways = true,
            CreateThumbnailWithTransform = true,   // applies EXIF orientation
            ShouldCache = false,
            MaxPixelSize = max
        };
        using var cg = src.CreateThumbnail(0, opts);
        if (cg == null) return null;
        using var ui = UIImage.FromImage(cg);
        using var jpg = ui.AsJPEG(0.88f);
        return jpg == null ? null : new ImageData { Jpeg = jpg.ToArray(), Width = (int)cg.Width, Height = (int)cg.Height };
    });
}
