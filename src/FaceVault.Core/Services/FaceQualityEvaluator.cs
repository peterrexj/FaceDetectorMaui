using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

public static class FaceQualityEvaluator
{
    /// <param name="sharpness">0..1 from the preprocessor.</param>
    public static FaceQuality Evaluate(DetectedFace face, int imageWidth, int imageHeight, float sharpness)
    {
        var facePx = Math.Min(face.Bounds.Width * imageWidth, face.Bounds.Height * imageHeight);
        var size = Math.Clamp((facePx - 24f) / (96f - 24f), 0f, 1f);
        var yaw = Math.Abs(face.Yaw ?? 0f);
        var roll = Math.Abs(face.Roll ?? 0f);
        var pose = Math.Clamp(1f - Math.Max(yaw / 55f, roll / 70f), 0f, 1f);
        var sharp = Math.Clamp(sharpness, 0f, 1f);
        var overall = (size * 0.4f + sharp * 0.3f + pose * 0.3f) * Math.Clamp(face.Confidence, 0f, 1f);
        return new FaceQuality { Overall = overall, Sharpness = sharp, Pose = pose, Size = size };
    }
}
