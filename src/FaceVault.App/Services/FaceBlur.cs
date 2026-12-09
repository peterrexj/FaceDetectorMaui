using SkiaSharp;

namespace FaceVault.App.Services;

/// <summary>Blurred copies of face thumbnails for people the free version keeps locked. Made once, cached on disk.
/// The blur is destructive (a ~12 px version scaled back up), so the original detail can't be recovered from the copy.</summary>
public static class FaceBlur
{
    public static string? Get(string? sourcePath)
    {
        if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath)) return null;
        try
        {
            var dir = Path.Combine(FileSystem.CacheDirectory, "locked-faces"); Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, Path.GetFileNameWithoutExtension(sourcePath) + ".jpg");
            if (File.Exists(dest)) return dest;
            using var src = SKBitmap.Decode(sourcePath);
            if (src == null) return null;
            const int Small = 12;
            var h = Math.Max(2, Small * src.Height / Math.Max(1, src.Width));
            using var tiny = src.Resize(new SKImageInfo(Small, h), SKSamplingOptions.Default);
            using var big = tiny.Resize(new SKImageInfo(Math.Min(src.Width, 160), Math.Min(src.Height, 160 * src.Height / Math.Max(1, src.Width))), new SKSamplingOptions(SKCubicResampler.Mitchell));
            using var data = SKImage.FromBitmap(big).Encode(SKEncodedImageFormat.Jpeg, 70);
            File.WriteAllBytes(dest, data.ToArray());
            return dest;
        }
        catch { return null; }
    }
}
