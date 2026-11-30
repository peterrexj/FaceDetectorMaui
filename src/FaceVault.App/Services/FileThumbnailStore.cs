using FaceVault.Core.Interfaces;

namespace FaceVault.App.Services;

/// <summary>Face + photo thumbnails live in private app storage. They are a regenerable cache, not authoritative data.</summary>
public sealed class FileThumbnailStore : IPhotoThumbnailStore
{
    private static string FacePath(Guid id)
    {
        var n = id.ToString("N");
        return Path.Combine(AppPaths.FaceThumbs, n[..2], n + ".jpg");
    }

    public async Task<string?> SaveFaceThumbnailAsync(Guid faceId, byte[] jpeg)
    {
        var p = FacePath(faceId);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        await File.WriteAllBytesAsync(p, jpeg);
        return p;
    }

    public string? GetFaceThumbnailPath(Guid faceId) { var p = FacePath(faceId); return File.Exists(p) ? p : null; }

    public static string PhotoThumbPath(string photoId)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(photoId)));
        return Path.Combine(AppPaths.PhotoThumbs, hash + ".jpg");
    }

    public Task DeleteAllAsync()
    {
        foreach (var dir in new[] { AppPaths.FaceThumbs, AppPaths.PhotoThumbs, AppPaths.Picked })
            try { Directory.Delete(dir, true); } catch { }
        return Task.CompletedTask;
    }
}
