using FaceVault.Core.Models;

namespace FaceVault.App.Services;

/// <summary>
/// Windows has no photo database to query, so "the library" is the folders on disk: your Pictures folder (and its
/// sub-folders) plus anything listed in the FACEVAULT_PHOTO_DIRS environment variable (separated by ';').
/// Photos stay where they are — only their path is remembered, and they're read on demand.
/// </summary>
public sealed partial class PlatformPhotoLibrary
{
    public const string IdPrefix = "win:";
    private const long MinBytes = 30 * 1024;   // skips icons, thumbnails and other small assets
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp", ".webp", ".gif" };

    public static IReadOnlyList<string> Folders()
    {
        var list = new List<string>();
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (!string.IsNullOrWhiteSpace(pictures)) list.Add(pictures);
        var extra = Environment.GetEnvironmentVariable("FACEVAULT_PHOTO_DIRS");
        if (!string.IsNullOrWhiteSpace(extra)) list.AddRange(extra.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return list.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // No folder picker on this platform yet: the whole library is scanned.
    public partial Task<IReadOnlyList<PhotoFolder>> GetFoldersAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PhotoFolder>>([]);

    public partial async IAsyncEnumerable<DevicePhoto> GetPhotosAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.Hidden };
        var files = new List<FileInfo>();
        foreach (var folder in Folders())
            foreach (var path in Directory.EnumerateFiles(folder, "*", options))
            {
                ct.ThrowIfCancellationRequested();
                if (!Extensions.Contains(Path.GetExtension(path))) continue;
                var info = new FileInfo(path);
                if (info.Length >= MinBytes) files.Add(info);
            }

        var n = 0;
        foreach (var f in files.OrderByDescending(f => f.LastWriteTimeUtc))
        {
            ct.ThrowIfCancellationRequested();
            yield return new DevicePhoto
            {
                Id = IdPrefix + f.FullName, FileName = f.Name, Width = 0, Height = 0,
                DateCreated = f.CreationTimeUtc, DateModified = f.LastWriteTimeUtc
            };
            if (++n % 200 == 0) await Task.Yield();
        }
    }

    public partial async Task<ImageData?> OpenPhotoAsync(string photoId, int maxLongEdge, CancellationToken ct)
    {
        if (!photoId.StartsWith(IdPrefix)) return null;
        var path = photoId[IdPrefix.Length..];
        return File.Exists(path) ? await ImageNormalizer.NormalizeFileAsync(path, maxLongEdge) : null;
    }
}
