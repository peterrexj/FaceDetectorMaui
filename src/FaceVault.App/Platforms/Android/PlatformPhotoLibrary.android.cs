using Android.Content;
using Android.Provider;
using FaceVault.Core.Models;

namespace FaceVault.App.Services;

public sealed partial class PlatformPhotoLibrary
{
    private static ContentResolver Resolver => Android.App.Application.Context.ContentResolver!;
    private static Android.Net.Uri Collection => MediaStore.Images.Media.ExternalContentUri!;

    public partial async IAsyncEnumerable<DevicePhoto> GetPhotosAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        string[] projection =
        [
            IBaseColumns.Id, MediaStore.IMediaColumns.DisplayName, MediaStore.IMediaColumns.Width, MediaStore.IMediaColumns.Height,
            MediaStore.IMediaColumns.DateAdded, MediaStore.IMediaColumns.DateModified
        ];
        // Scoped storage: only MediaStore ids are used, never file paths. An optional folder (bucket) filter limits the scan.
        string? selection = null; string[]? args = null;
        if (FolderFilter is { Count: > 0 } folders)
        {
            args = folders.ToArray();
            selection = $"{MediaStore.Images.ImageColumns.BucketId} IN ({string.Join(",", args.Select(_ => "?"))})";
        }
        using var cursor = Resolver.Query(Collection, projection, selection, args, MediaStore.IMediaColumns.DateAdded + " DESC");
        if (cursor == null) yield break;
        var iId = cursor.GetColumnIndexOrThrow(IBaseColumns.Id);
        var iName = cursor.GetColumnIndexOrThrow(MediaStore.IMediaColumns.DisplayName);
        var iW = cursor.GetColumnIndexOrThrow(MediaStore.IMediaColumns.Width);
        var iH = cursor.GetColumnIndexOrThrow(MediaStore.IMediaColumns.Height);
        var iAdd = cursor.GetColumnIndexOrThrow(MediaStore.IMediaColumns.DateAdded);
        var iMod = cursor.GetColumnIndexOrThrow(MediaStore.IMediaColumns.DateModified);
        var n = 0;
        while (cursor.MoveToNext())
        {
            ct.ThrowIfCancellationRequested();
            yield return new DevicePhoto
            {
                Id = cursor.GetLong(iId).ToString(), FileName = cursor.GetString(iName),
                Width = cursor.GetInt(iW), Height = cursor.GetInt(iH),
                DateCreated = DateTimeOffset.FromUnixTimeSeconds(cursor.GetLong(iAdd)).UtcDateTime,
                DateModified = DateTimeOffset.FromUnixTimeSeconds(cursor.GetLong(iMod)).UtcDateTime
            };
            if (++n % 200 == 0) await Task.Yield();
        }
    }

    private static bool IsPartialAccess()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(34)) return false;
        var ctx = Android.App.Application.Context;
        return ctx.CheckSelfPermission("android.permission.READ_MEDIA_VISUAL_USER_SELECTED") == Android.Content.PM.Permission.Granted
            && ctx.CheckSelfPermission("android.permission.READ_MEDIA_IMAGES") != Android.Content.PM.Permission.Granted;
    }

    /// <summary>Photo ids in one bucket (folder), queried independently of <see cref="FolderFilter"/> so it never races a scan.</summary>
    public partial Task<IReadOnlyList<string>> GetPhotoIdsInFolderAsync(string folderId, CancellationToken ct)
        => Task.Run<IReadOnlyList<string>>(() =>
        {
            var list = new List<string>();
            using var cursor = Resolver.Query(Collection, [IBaseColumns.Id], $"{MediaStore.Images.ImageColumns.BucketId} = ?", [folderId], MediaStore.IMediaColumns.DateAdded + " DESC");
            if (cursor == null) return list;
            var iId = cursor.GetColumnIndexOrThrow(IBaseColumns.Id);
            while (cursor.MoveToNext())
            {
                ct.ThrowIfCancellationRequested();
                list.Add(cursor.GetLong(iId).ToString());
            }
            return list;
        }, ct);

    public partial Task<IReadOnlyList<PhotoFolder>> GetFoldersAsync(CancellationToken ct)
        => Task.Run<IReadOnlyList<PhotoFolder>>(() =>
        {
            string[] projection = [MediaStore.Images.ImageColumns.BucketId, MediaStore.Images.ImageColumns.BucketDisplayName];
            using var cursor = Resolver.Query(Collection, projection, null, null, null);
            var map = new Dictionary<string, (string Name, int Count)>();
            if (cursor == null) return [];
            var iId = cursor.GetColumnIndexOrThrow(projection[0]); var iName = cursor.GetColumnIndexOrThrow(projection[1]);
            while (cursor.MoveToNext())
            {
                ct.ThrowIfCancellationRequested();
                var id = cursor.GetString(iId); if (id == null) continue;
                map[id] = map.TryGetValue(id, out var e) ? (e.Name, e.Count + 1) : (cursor.GetString(iName) ?? "Other", 1);
            }
            return map.Select(kv => new PhotoFolder(kv.Key, kv.Value.Name, kv.Value.Count)).OrderByDescending(f => f.Count).ToList();
        }, ct);

    public partial async Task<ImageData?> OpenPhotoAsync(string photoId, int maxLongEdge, CancellationToken ct)
    {
        if (!long.TryParse(photoId, out var id)) return null;
        var uri = ContentUris.WithAppendedId(Collection, id)!;
        await using var stream = Resolver.OpenInputStream(uri);
        return stream == null ? null : await ImageNormalizer.NormalizeAsync(stream, maxLongEdge);
    }
}
