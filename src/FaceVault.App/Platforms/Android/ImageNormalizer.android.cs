using Android.Graphics;
using Android.Media;
using FaceVault.Core.Models;
using Stream = System.IO.Stream;

namespace FaceVault.App.Services;

public static partial class ImageNormalizer
{
    public static partial Task<ImageData?> NormalizeAsync(Stream source, int maxLongEdge) => Task.Run<ImageData?>(() =>
    {
        using var ms = new MemoryStream();
        source.CopyTo(ms);
        var bytes = ms.ToArray();

        var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) return null;

        var sample = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= maxLongEdge) sample *= 2;
        using var decoded = BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, new BitmapFactory.Options { InSampleSize = sample });
        if (decoded == null) return null;

        var rotation = 0; var flip = false;
        try
        {
            using var exif = new ExifInterface(new MemoryStream(bytes));
            switch (exif.GetAttributeInt(ExifInterface.TagOrientation, 1))
            {
                case 3: rotation = 180; break;
                case 6: rotation = 90; break;
                case 8: rotation = 270; break;
                case 2: flip = true; break;
                case 4: rotation = 180; flip = true; break;
                case 5: rotation = 90; flip = true; break;
                case 7: rotation = 270; flip = true; break;
            }
        }
        catch { /* no EXIF */ }

        var scale = (float)maxLongEdge / Math.Max(decoded.Width, decoded.Height);
        using var m = new Matrix();
        if (flip) m.PostScale(-1, 1);
        if (rotation != 0) m.PostRotate(rotation);
        if (scale < 1f) m.PostScale(scale, scale);
        using var final = Bitmap.CreateBitmap(decoded, 0, 0, decoded.Width, decoded.Height, m, true)!;
        using var outStream = new MemoryStream();
        final.Compress(Bitmap.CompressFormat.Jpeg!, 88, outStream);
        return new ImageData { Jpeg = outStream.ToArray(), Width = final.Width, Height = final.Height };
    });
}
