using FaceVault.Core.Models;

namespace FaceVault.App.Services;

/// <summary>Decodes any image (JPEG/HEIC/PNG), applies EXIF orientation and downsamples to a bounded JPEG.</summary>
public static partial class ImageNormalizer
{
    public static partial Task<ImageData?> NormalizeAsync(Stream source, int maxLongEdge);

    public static async Task<ImageData?> NormalizeFileAsync(string path, int maxLongEdge)
    {
        await using var fs = File.OpenRead(path);
        return await NormalizeAsync(fs, maxLongEdge);
    }
}
