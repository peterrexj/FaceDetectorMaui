using SQLite;

namespace FaceVault.Core.Data.Entities;

[Table("Photos")]
public sealed class PhotoEntity
{
    /// <summary>Platform asset id (MediaStore id / PHAsset localIdentifier). No photo bytes are stored.</summary>
    [PrimaryKey] public string Id { get; set; } = "";
    public string? FileName { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public DateTime DateCreated { get; set; }
    public DateTime DateModified { get; set; }
    [Indexed] public int ScanStatus { get; set; }
    public DateTime? LastScanned { get; set; }
    public string? ScanVersion { get; set; }
    public string? ContentFingerprint { get; set; }
    public string? LastError { get; set; }
    public int FaceCount { get; set; }
}

[Table("Faces")]
public sealed class FaceEntity
{
    [PrimaryKey] public Guid Id { get; set; }
    [Indexed] public string PhotoId { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public float? Roll { get; set; }
    public float? Yaw { get; set; }
    public byte[]? Embedding { get; set; }
    public string? EmbeddingModelVersion { get; set; }
    public float QualityScore { get; set; }
    public DateTime CreatedAt { get; set; }
}

[Table("Persons")]
public sealed class PersonEntity
{
    [PrimaryKey] public Guid Id { get; set; }
    public string? DisplayName { get; set; }
    public bool IsNamed { get; set; }
    public Guid? RepresentativeFaceId { get; set; }
    /// <summary>The face the user picked as this person's main picture. Kept until that face is no longer theirs.</summary>
    public Guid? PrimaryFaceId { get; set; }
    /// <summary>"Stop tracking": hidden from People and every suggestion, but their faces stay linked so new photos of them don't resurface as unknown people.</summary>
    public bool IsIgnored { get; set; }
    /// <summary>Starred by the user: shown on Home and listed first on People.</summary>
    public bool IsFavorite { get; set; }
    /// <summary>"Remove this person": a soft delete. While set, hidden everywhere except "Recently removed", where it can be restored.
    /// Faces/links are left untouched so a restore brings everything back exactly. Purged for good after a while (see PersonService.PurgeDeletedAsync).</summary>
    [Indexed] public DateTime? DeletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

[Table("PersonFaces")]
public sealed class PersonFaceEntity
{
    /// <summary>Composite key materialised as a string because sqlite-net supports single-column keys.</summary>
    [PrimaryKey] public string Key { get; set; } = "";
    [Indexed] public Guid PersonId { get; set; }
    [Indexed] public Guid FaceId { get; set; }
    public float Confidence { get; set; }
    public bool IsConfirmed { get; set; }
    /// <summary>FaceAssignmentState. UserRejected rows are never reassigned automatically.</summary>
    public int State { get; set; }

    public static string MakeKey(Guid personId, Guid faceId) => $"{personId:N}:{faceId:N}";
}

[Table("ScanJobs")]
public sealed class ScanJobEntity
{
    [PrimaryKey] public Guid Id { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int PhotosProcessed { get; set; }
    public int FacesDetected { get; set; }
    public int FacesEmbedded { get; set; }
    public int Failures { get; set; }
    public int State { get; set; }
}

/// <summary>An audit entry for a merge, captured at the time it happened (names are a snapshot, not a live link,
/// so the history still reads sensibly after people are renamed, merged again, or removed). View-only: undo the
/// merge itself from its own Undo banner right after it happens, or fix individual faces later from the target
/// person's Confirmed tab — this is a record, not a second undo mechanism.</summary>
[Table("MergeHistory")]
public sealed class MergeHistoryEntity
{
    [PrimaryKey] public Guid Id { get; set; }
    public DateTime MergedAt { get; set; }
    public Guid TargetId { get; set; }
    public string TargetName { get; set; } = "";
    /// <summary>The absorbed people's names, "; "-joined (there is no live id to keep once they're deleted).</summary>
    public string SourceNames { get; set; } = "";
    public int FaceCount { get; set; }
}

[Table("Settings")]
public sealed class SettingEntity
{
    [PrimaryKey] public string Key { get; set; } = "";
    public string? Value { get; set; }
}
