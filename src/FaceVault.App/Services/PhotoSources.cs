using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.App.Services;

/// <summary>
/// Photos the user picks with the system picker are copied into private storage (id "picked:{guid}") so they can be
/// re-opened later. Everything else is delegated to the platform photo library.
/// </summary>
public sealed class CompositePhotoLibrary(PlatformPhotoLibrary platform) : IPhotoLibrary
{
    public const string PickedPrefix = "picked:";

    public Task<PhotoPermissionResult> RequestPermissionAsync() => platform.RequestPermissionAsync();
    public Task<PhotoPermissionResult> CheckPermissionAsync() => platform.CheckPermissionAsync();
    public IAsyncEnumerable<DevicePhoto> GetPhotosAsync(CancellationToken ct = default) => platform.GetPhotosAsync(ct);
    public Task<IReadOnlyList<PhotoFolder>> GetFoldersAsync(CancellationToken ct = default) => platform.GetFoldersAsync(ct);
    public Task<IReadOnlyList<string>> GetPhotoIdsInFolderAsync(string folderId, CancellationToken ct = default) => platform.GetPhotoIdsInFolderAsync(folderId, ct);
    public IReadOnlyCollection<string>? FolderFilter { get => platform.FolderFilter; set => platform.FolderFilter = value; }

    public async Task<ImageData?> OpenPhotoAsync(string photoId, int maxLongEdge, CancellationToken ct = default)
    {
        if (!photoId.StartsWith(PickedPrefix)) return await platform.OpenPhotoAsync(photoId, maxLongEdge, ct);
        var path = PickedPath(photoId);
        return File.Exists(path) ? await ImageNormalizer.NormalizeFileAsync(path, maxLongEdge) : null;
    }

    public static string PickedPath(string photoId) => Path.Combine(AppPaths.Picked, photoId[PickedPrefix.Length..] + ".img");

    /// <summary>Copy a picker result into private storage and describe it as a DevicePhoto.</summary>
    public static async Task<DevicePhoto> ImportAsync(FileResult file)
    {
        // The id is the file's content hash, so choosing the same photo again re-opens it (with its names)
        // instead of adding another copy to the grid.
        var tmp = Path.Combine(AppPaths.Picked, Guid.NewGuid().ToString("N") + ".tmp");
        await using (var src = await file.OpenReadAsync())
        await using (var dst = File.Create(tmp))
            await src.CopyToAsync(dst);
        string hash;
        await using (var fs = File.OpenRead(tmp))
            hash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(fs))[..32].ToLowerInvariant();
        var photoId = PickedPrefix + hash;
        if (File.Exists(PickedPath(photoId))) File.Delete(tmp); else File.Move(tmp, PickedPath(photoId));
        var img = await ImageNormalizer.NormalizeFileAsync(PickedPath(photoId), 256);
        var now = DateTime.UtcNow;
        return new DevicePhoto { Id = photoId, FileName = file.FileName, Width = img?.Width ?? 0, Height = img?.Height ?? 0, DateCreated = now, DateModified = now };
    }
}

/// <summary>Cached photo thumbnails for grids; generated lazily from the library at first use.</summary>
public sealed class PhotoImageService(IPhotoLibrary library)
{
    public async Task<string?> GetThumbnailPathAsync(string photoId, int edge = 360)
    {
        var path = FileThumbnailStore.PhotoThumbPath(photoId);
        if (File.Exists(path)) return path;
        try
        {
            var img = await library.OpenPhotoAsync(photoId, edge);
            if (img == null) return null;
            await File.WriteAllBytesAsync(path, img.Jpeg);
            return path;
        }
        catch { return null; }
    }
}
