namespace FaceVault.Core.Models;

public enum FaceAssignmentState { Unknown = 0, PossibleMatch = 1, AutomaticMatch = 2, UserConfirmed = 3, UserRejected = 4 }
public enum MatchConfidence { None, Possible, Strong }
public enum ScanState { Pending, Running, Paused, Completed, Cancelled, Failed }
public enum PhotoScanStatus { Pending = 0, Scanned = 1, Failed = 2, Stale = 3 }
public enum ScanMode { Balanced, Fast, BatterySaver }

public sealed record FaceMatch(Guid PersonId, float Score, MatchConfidence Confidence);

public sealed record ScanProgress(
    int PhotosTotal, int PhotosProcessed, int PhotosFailed, int FacesFound, int PeopleDiscovered,
    double PhotosPerSecond, ScanState State, string? CurrentPhoto = null, string? Phase = null, bool LimitReached = false);

/// <summary>Versions of every pipeline stage; a change marks stored results stale (plan §33/34).</summary>
public static class PipelineVersions
{
    public const int Detector = 1;
    public const int Preprocess = 1;
    public const int Clustering = 1;
    public const string ScanVersion = "d1-p1";
}

/// <summary>
/// Thresholds are configuration, not constants. Defaults are provisional starting points for a
/// MobileFaceNet/ArcFace-style model (cosine similarity) and MUST be calibrated against labelled data.
/// </summary>
public sealed class RecognitionOptions
{
    public float StrongMatchThreshold { get; set; } = 0.55f;
    public float PossibleMatchThreshold { get; set; } = 0.42f;
    public float ClusterThreshold { get; set; } = 0.50f;
    public int ClusterMinPoints { get; set; } = 2;
    public float MinQuality { get; set; } = 0.25f;
    public int MaxPrototypesPerPerson { get; set; } = 8;
    public float PrototypeDiversity { get; set; } = 0.9f;

    /// <summary>Starts from a model's own score scale (every model spreads "same person" and "different person" differently).</summary>
    public static RecognitionOptions For(EmbeddingModelSpec spec) => new()
    {
        StrongMatchThreshold = spec.StrongMatch, PossibleMatchThreshold = spec.PossibleMatch, ClusterThreshold = spec.ClusterThreshold
    };
}
