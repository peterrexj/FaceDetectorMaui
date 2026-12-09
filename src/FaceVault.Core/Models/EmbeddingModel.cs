namespace FaceVault.Core.Models;

/// <summary>How the aligned 112×112 RGB face is scaled before it goes into a model.</summary>
public enum InputScaling
{
    /// <summary>(pixel − 127.5) / 127.5, range −1..1 (InsightFace / ArcFace models).</summary>
    SignedUnit,
    /// <summary>Raw pixel values 0..255; the model's own graph subtracts the mean and scales (OpenCV SFace).</summary>
    Raw255
}

/// <summary>
/// Everything that differs between face-recognition models: which file, what it expects, how its scores are distributed.
/// Embeddings from different models are NOT comparable, so <see cref="ModelVersion"/> is stored with every face and a
/// change triggers a gradual re-scan.
/// </summary>
public sealed record EmbeddingModelSpec(
    string Id,
    string ModelVersion,
    string DisplayName,
    string AssetName,
    int Dimensions,
    InputScaling Input,
    string Licence,
    bool CommercialUse,
    float StrongMatch,
    float ClusterThreshold)
{
    /// <summary>Possible matches sit a fixed step below strong ones (same rule the Settings slider uses).</summary>
    public float PossibleMatch => Math.Max(0.2f, StrongMatch - 0.13f);

    /// <summary>Models trained on non-commercial data: usable for development and benchmarking only. See Resources/Docs/LICENSING.md.</summary>
    public bool ResearchOnly => !CommercialUse;

    /// <summary>Settings are stored per model, because score scales differ. InsightFace keeps the original keys.</summary>
    public string SettingKey(string baseKey) => Id == EmbeddingModels.InsightFaceId ? baseKey : $"{baseKey}:{Id}";
}

public static class EmbeddingModels
{
    public const string InsightFaceId = "insightface-w600k-mbf";
    public const string SFaceId = "opencv-sface";

    /// <summary>InsightFace buffalo_sc w600k_mbf. NON-COMMERCIAL weights: keep for development and as the benchmark baseline only.</summary>
    public static readonly EmbeddingModelSpec InsightFace = new(
        InsightFaceId, "w600k_mbf-1", "InsightFace w600k_mbf (research only)", "face_embedding.onnx", 512, InputScaling.SignedUnit,
        "InsightFace pretrained models: non-commercial research use only", CommercialUse: false, StrongMatch: 0.55f, ClusterThreshold: 0.50f);

    /// <summary>OpenCV Zoo SFace (MobileFaceNet, SFace loss), Apache 2.0. Thresholds are PROVISIONAL until the benchmark has run on labelled data.
    /// SFace scores different people about 0.10 higher than w600k_mbf does (median 0.125 vs 0.023 in the first benchmark run), so its cut-offs sit above
    /// the InsightFace ones even though OpenCV's own verification cut-off is cosine 0.363.</summary>
    public static readonly EmbeddingModelSpec SFace = new(
        SFaceId, "sface-2021dec-1", "OpenCV SFace", "face_recognition_sface_2021dec.onnx", 128, InputScaling.Raw255,
        "Apache License 2.0 (OpenCV Zoo)", CommercialUse: true, StrongMatch: 0.60f, ClusterThreshold: 0.55f);

    public static IReadOnlyList<EmbeddingModelSpec> All { get; } = [SFace, InsightFace];

    public static EmbeddingModelSpec ById(string? id) => All.FirstOrDefault(m => m.Id == id) ?? Default;

    /// <summary>Release builds use the commercially usable model; Debug builds keep InsightFace so existing test data is untouched.</summary>
    public static EmbeddingModelSpec Default =>
#if DEBUG
        InsightFace;
#else
        SFace;
#endif

    /// <summary>Converts the preprocessor's tensor (always SignedUnit) to what <paramref name="spec"/> expects. Returns the same array when no change is needed.</summary>
    public static float[] ConvertInput(float[] signedUnit, InputScaling target)
    {
        if (target == InputScaling.SignedUnit) return signedUnit;
        var raw = new float[signedUnit.Length];
        for (var i = 0; i < raw.Length; i++) raw[i] = signedUnit[i] * 127.5f + 127.5f;
        return raw;
    }
}
