using FaceVault.Core.Models;
using Photos;

namespace FaceVault.App.Services;

public sealed partial class PlatformPhotoLibrary
{
    /// <summary>Albums: the ones you made, plus the useful built-in ones (Recents, Favorites, Screenshots, Selfies…). Id = the album's local identifier.</summary>
    public partial Task<IReadOnlyList<PhotoFolder>> GetFoldersAsync(CancellationToken ct)
        => Task.Run<IReadOnlyList<PhotoFolder>>(() =>
        {
            var images = new PHFetchOptions { Predicate = Foundation.NSPredicate.FromFormat("mediaType == %d", (Foundation.NSNumber)(int)PHAssetMediaType.Image) };
            var list = new List<PhotoFolder>();
            void Collect(PHFetchResult result, bool skipEmpty)
            {
                for (var i = 0; i < (int)result.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (result.ObjectAt(i) is not PHAssetCollection c) continue;
                    using var assets = PHAsset.FetchAssets(c, images);
                    var n = (int)assets.Count;
                    if (n == 0 && skipEmpty) continue;
                    list.Add(new PhotoFolder(c.LocalIdentifier, c.LocalizedTitle ?? "Album", n));
                }
            }
            using (var smart = PHAssetCollection.FetchAssetCollections(PHAssetCollectionType.SmartAlbum, PHAssetCollectionSubtype.Any, null)) Collect(smart, true);
            using (var user = PHAssetCollection.FetchAssetCollections(PHAssetCollectionType.Album, PHAssetCollectionSubtype.Any, null)) Collect(user, true);
            // "Recents" covers everything; keep it first, then the rest by size.
            return list.OrderByDescending(f => f.Name == "Recents").ThenByDescending(f => f.Count).ToList();
        }, ct);

    /// <summary>Photo ids in one album, queried independently of <see cref="FolderFilter"/> so it never races a scan.</summary>
    public partial Task<IReadOnlyList<string>> GetPhotoIdsInFolderAsync(string folderId, CancellationToken ct)
        => Task.Run<IReadOnlyList<string>>(() =>
        {
            using var found = PHAssetCollection.FetchAssetCollections([folderId], null);
            if ((int)found.Count == 0 || found.ObjectAt(0) is not PHAssetCollection c) return [];
            var images = new PHFetchOptions
            {
                Predicate = Foundation.NSPredicate.FromFormat("mediaType == %d", (Foundation.NSNumber)(int)PHAssetMediaType.Image),
                SortDescriptors = [new Foundation.NSSortDescriptor("creationDate", false)]
            };
            using var assets = PHAsset.FetchAssets(c, images);
            var list = new List<string>();
            for (var i = 0; i < (int)assets.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (assets.ObjectAt(i) is PHAsset a) list.Add(a.LocalIdentifier);
            }
            return (IReadOnlyList<string>)list;
        }, ct);

    public partial async IAsyncEnumerable<DevicePhoto> GetPhotosAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        // Under limited access the fetch returns only the photos the user shared.
        var options = new PHFetchOptions { SortDescriptors = [new Foundation.NSSortDescriptor("creationDate", false)] };
        // With a folder (album) filter, read just those albums; an asset in several chosen albums is only listed once.
        var sources = new List<PHFetchResult>();
        if (FolderFilter is { Count: > 0 } albums)
        {
            using var found = PHAssetCollection.FetchAssetCollections(albums.ToArray(), null);
            for (var k = 0; k < (int)found.Count; k++)
                if (found.ObjectAt(k) is PHAssetCollection c) sources.Add(PHAsset.FetchAssets(c, options));
        }
        else sources.Add(PHAsset.FetchAssets(PHAssetMediaType.Image, options));
        var seen = new HashSet<string>();
        foreach (var fetch in sources)
        for (var i = 0; i < (int)fetch.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (fetch.ObjectAt(i) is not PHAsset a || a.MediaType != PHAssetMediaType.Image || !seen.Add(a.LocalIdentifier)) continue;
            var created = a.CreationDate is { } c ? (DateTime)c : DateTime.MinValue;
            var modified = a.ModificationDate is { } m ? (DateTime)m : created;
            yield return new DevicePhoto
            {
                Id = a.LocalIdentifier, Width = (int)a.PixelWidth, Height = (int)a.PixelHeight,
                DateCreated = created.ToUniversalTime(), DateModified = modified.ToUniversalTime()
            };
            if (i % 200 == 0) await Task.Yield();
        }
    }

    public partial async Task<ImageData?> OpenPhotoAsync(string photoId, int maxLongEdge, CancellationToken ct)
    {
        using var assets = PHAsset.FetchAssetsUsingLocalIdentifiers([photoId], null);
        if (assets.Count == 0 || assets.ObjectAt(0) is not PHAsset asset) return null;

        var tcs = new TaskCompletionSource<Foundation.NSData?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var opts = new PHImageRequestOptions
        {
            NetworkAccessAllowed = true,                       // iCloud-backed originals
            DeliveryMode = PHImageRequestOptionsDeliveryMode.HighQualityFormat,
            Version = PHImageRequestOptionsVersion.Current
        };
        PHImageManager.DefaultManager.RequestImageDataAndOrientation(asset, opts, (data, _, _, _) => tcs.TrySetResult(data));
        using var reg = ct.Register(() => tcs.TrySetCanceled());
        using var nsData = await tcs.Task;
        if (nsData == null) return null;
        using var stream = nsData.AsStream();
        return await ImageNormalizer.NormalizeAsync(stream, maxLongEdge);
    }
}
