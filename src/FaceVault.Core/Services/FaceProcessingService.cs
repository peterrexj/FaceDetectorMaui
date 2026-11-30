using FaceVault.Core.Data.Entities;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

public sealed record ProcessedFace(FaceEntity Entity, byte[]? Thumbnail);
public sealed record ProcessedPhoto(IReadOnlyList<ProcessedFace> Faces);

/// <summary>Detect → quality → align/crop → embed → normalise. UI-independent; persistence is the caller's job.</summary>
public sealed class FaceProcessingService(
    IFaceDetector detector, IFacePreprocessor preprocessor, IFaceEmbedder embedder, RecognitionOptions options)
{
    public async Task<ProcessedPhoto> ProcessAsync(ImageData image, string photoId, CancellationToken ct)
    {
        var detections = await detector.DetectAsync(image, ct);
        var result = new List<ProcessedFace>(detections.Count);
        foreach (var d in detections)
        {
            ct.ThrowIfCancellationRequested();
            var bounds = d.Bounds.Clamp();
            if (bounds.Width <= 0 || bounds.Height <= 0) continue;

            float[]? embedding = null;
            byte[]? thumb = null;
            float sharpness = 0;
            try
            {
                var crop = preprocessor.Prepare(image, d);
                sharpness = crop.Sharpness;
                thumb = crop.ThumbnailJpeg;
                var quality = FaceQualityEvaluator.Evaluate(d, image.Width, image.Height, sharpness);
                if (embedder.IsAvailable && quality.Overall >= options.MinQuality)
                {
                    embedding = await embedder.GenerateEmbeddingAsync(crop, ct);
                    VectorMath.Normalize(embedding);
                }
                result.Add(Build(photoId, d, bounds, embedding, quality.Overall, thumb));
            }
            catch (OperationCanceledException) { throw; }
            catch
            {
                // One bad face must not lose the photo's other faces.
                var q = FaceQualityEvaluator.Evaluate(d, image.Width, image.Height, sharpness);
                result.Add(Build(photoId, d, bounds, null, q.Overall, thumb));
            }
        }
        return new ProcessedPhoto(result);
    }

    private FaceEntity MakeEntity(string photoId, DetectedFace d, NormalizedRect b, float[]? emb, float quality) => new()
    {
        Id = Guid.NewGuid(), PhotoId = photoId, X = b.X, Y = b.Y, Width = b.Width, Height = b.Height,
        Roll = d.Roll, Yaw = d.Yaw, QualityScore = quality, CreatedAt = DateTime.UtcNow,
        Embedding = emb == null ? null : VectorMath.ToBytes(emb),
        EmbeddingModelVersion = emb == null ? null : embedder.ModelVersion
    };

    private ProcessedFace Build(string photoId, DetectedFace d, NormalizedRect b, float[]? emb, float q, byte[]? thumb)
        => new(MakeEntity(photoId, d, b, emb, q), thumb);
}
