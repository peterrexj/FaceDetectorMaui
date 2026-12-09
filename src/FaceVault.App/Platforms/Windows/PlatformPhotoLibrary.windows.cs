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
        list.AddRange(AddedFolders());
        var extra = Environment.GetEnvironmentVariable("FACEVAULT_PHOTO_DIRS");
        if (!string.IsNullOrWhiteSpace(extra)) list.AddRange(extra.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return list.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private const string AddedKey = "win_added_folders";

    /// <summary>Folders the user added with "Add a folder" (on top of Pictures).</summary>
    public static IReadOnlyList<string> AddedFolders()
        => Preferences.Default.Get(AddedKey, "").Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();

    public static void AddFolder(string path)
    {
        var list = AddedFolders().ToList();
        if (!list.Contains(path, StringComparer.OrdinalIgnoreCase)) list.Add(path);
        Preferences.Default.Set(AddedKey, string.Join('|', list));
    }

    public static void RemoveFolder(string path)
        => Preferences.Default.Set(AddedKey, string.Join('|', AddedFolders().Where(p => !p.Equals(path, StringComparison.OrdinalIgnoreCase))));

    /// <summary>The folders photos are read from; the id is the full path. Only the top level is counted here to keep this quick; scanning goes through sub-folders.</summary>
    public partial Task<IReadOnlyList<PhotoFolder>> GetFoldersAsync(CancellationToken ct)
        => Task.Run<IReadOnlyList<PhotoFolder>>(() => Folders().Select(f =>
        {
            var name = new DirectoryInfo(f).Name;
            var count = 0;
            try { count = Directory.EnumerateFiles(f, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Count(p => Extensions.Contains(Path.GetExtension(p))); } catch { }
            return new PhotoFolder(f, name, count);
        }).ToList(), ct);

    /// <summary>Photo ids in one folder, queried independently of <see cref="FolderFilter"/> so it never races a scan.</summary>
    public partial Task<IReadOnlyList<string>> GetPhotoIdsInFolderAsync(string folderId, CancellationToken ct)
        => Task.Run<IReadOnlyList<string>>(() =>
        {
            if (!Directory.Exists(folderId)) return [];
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.Hidden };
            var list = new List<string>();
            foreach (var path in Directory.EnumerateFiles(folderId, "*", options))
            {
                ct.ThrowIfCancellationRequested();
                if (!Extensions.Contains(Path.GetExtension(path))) continue;
                var info = new FileInfo(path);
                if (info.Length >= MinBytes) list.Add(IdPrefix + info.FullName);
            }
            return (IReadOnlyList<string>)list;
        }, ct);

    public partial async IAsyncEnumerable<DevicePhoto> GetPhotosAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.Hidden };
        var files = new List<FileInfo>();
        var chosen = FolderFilter is { Count: > 0 } sel ? Folders().Where(f => sel.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList() : Folders().ToList();
        foreach (var folder in chosen)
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
