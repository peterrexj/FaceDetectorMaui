using FaceVault.Core.Models;

namespace FaceVault.Core.Interfaces;

public interface IPhotoLibrary
{
    Task<PhotoPermissionResult> RequestPermissionAsync();
    Task<PhotoPermissionResult> CheckPermissionAsync();
    IAsyncEnumerable<DevicePhoto> GetPhotosAsync(CancellationToken ct = default);
    /// <summary>The folders (albums) photos live in, with counts. Empty when the platform has no such notion here.</summary>
    Task<IReadOnlyList<PhotoFolder>> GetFoldersAsync(CancellationToken ct = default);
    /// <summary>Limit <see cref="GetPhotosAsync"/> to these folder ids; null = the whole library. Used for scanning —
    /// don't repurpose this for browsing (see <see cref="GetPhotoIdsInFolderAsync"/>), a scan may be reading it concurrently.</summary>
    IReadOnlyCollection<string>? FolderFilter { get; set; }
    /// <summary>Every photo id currently in one folder — for browsing by folder. Independent of <see cref="FolderFilter"/>.</summary>
    Task<IReadOnlyList<string>> GetPhotoIdsInFolderAsync(string folderId, CancellationToken ct = default);
    /// <summary>Returns an oriented JPEG whose long edge is at most <paramref name="maxLongEdge"/>.</summary>
    Task<ImageData?> OpenPhotoAsync(string photoId, int maxLongEdge, CancellationToken ct = default);
}

public interface IFaceDetector
{
    Task<IReadOnlyList<DetectedFace>> DetectAsync(ImageData image, CancellationToken ct = default);
}

/// <summary>Model-specific preprocessing (alignment, crop, resize, normalise).</summary>
public interface IFacePreprocessor
{
    int InputWidth { get; }
    int InputHeight { get; }
    FaceCrop Prepare(ImageData source, DetectedFace face);
    /// <summary>Square thumbnail (JPEG) of a face for the UI.</summary>
    byte[]? CreateThumbnail(ImageData source, NormalizedRect bounds, int size);
}

public interface IFaceEmbedder
{
    int Dimensions { get; }
    string ModelVersion { get; }
    bool IsAvailable { get; }
    Task<float[]> GenerateEmbeddingAsync(FaceCrop crop, CancellationToken ct = default);
}

public interface IFaceMatcher
{
    FaceMatch? FindBestMatch(float[] embedding, IReadOnlyList<PersonPrototypes> people, Guid? faceId = null);
}

public sealed record PersonPrototypes(Guid PersonId, IReadOnlyList<float[]> Embeddings, IReadOnlySet<Guid> RejectedFaceIds);

public interface IFaceClusterer
{
    /// <summary>Groups faces; returns clusters (lists of indices). Noise is omitted.</summary>
    IReadOnlyList<IReadOnlyList<int>> Cluster(IReadOnlyList<float[]> embeddings);
}

public interface IPhotoThumbnailStore
{
    Task<string?> SaveFaceThumbnailAsync(Guid faceId, byte[] jpeg);
    string? GetFaceThumbnailPath(Guid faceId);
    Task DeleteAllAsync();
}
