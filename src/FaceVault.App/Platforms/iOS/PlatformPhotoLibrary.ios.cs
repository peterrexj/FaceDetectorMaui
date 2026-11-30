using FaceVault.Core.Models;
using Photos;

namespace FaceVault.App.Services;

public sealed partial class PlatformPhotoLibrary
{
    // No folder picker on this platform yet: the whole library is scanned.
    public partial Task<IReadOnlyList<PhotoFolder>> GetFoldersAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<PhotoFolder>>([]);

    public partial async IAsyncEnumerable<DevicePhoto> GetPhotosAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        // Under limited access the fetch returns only the photos the user shared.
        var options = new PHFetchOptions { SortDescriptors = [new Foundation.NSSortDescriptor("creationDate", false)] };
        using var fetch = PHAsset.FetchAssets(PHAssetMediaType.Image, options);
        var count = (int)fetch.Count;
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (fetch.ObjectAt(i) is not PHAsset a) continue;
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
