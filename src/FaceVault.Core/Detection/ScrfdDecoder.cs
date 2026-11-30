using FaceVault.Core.Models;

namespace FaceVault.Core.Detection;

/// <summary>
/// Turns the raw outputs of InsightFace's SCRFD detector (det_500m) into <see cref="DetectedFace"/>s.
/// The model runs on a letterboxed square input and emits, for strides 8/16/32, a score, a box-distance and a
/// 5-point landmark tensor (two anchors per grid cell). Pure maths — no ONNX types — so it is unit-testable anywhere.
/// </summary>
public static class ScrfdDecoder
{
    public static readonly int[] Strides = [8, 16, 32];
    public const int AnchorsPerCell = 2;

    private readonly record struct Raw(float X1, float Y1, float X2, float Y2, float Score, float[] Kps);

    /// <param name="scores">Per stride: one score per anchor.</param>
    /// <param name="boxes">Per stride: 4 distances (left, top, right, bottom, in stride units) per anchor.</param>
    /// <param name="kps">Per stride: 10 values (5 x/y offsets, in stride units) per anchor.</param>
    /// <param name="inputSize">Side of the square model input.</param>
    /// <param name="scale">Model-input pixels per original-image pixel (the letterbox scale).</param>
    public static IReadOnlyList<DetectedFace> Decode(
        IReadOnlyList<float[]> scores, IReadOnlyList<float[]> boxes, IReadOnlyList<float[]> kps,
        int inputSize, float scale, int originalWidth, int originalHeight, float scoreThreshold = 0.5f, float nmsIou = 0.4f)
    {
        var raw = new List<Raw>();
        for (var level = 0; level < Strides.Length; level++)
        {
            var stride = Strides[level];
            var cells = inputSize / stride;
            var s = scores[level]; var b = boxes[level]; var k = kps[level];
            for (var i = 0; i < s.Length; i++)
            {
                if (s[i] < scoreThreshold) continue;
                var cell = i / AnchorsPerCell;
                var cx = (cell % cells) * stride; var cy = (cell / cells) * stride;
                var kp = new float[10];
                for (var p = 0; p < 5; p++)
                {
                    kp[p * 2] = (cx + k[i * 10 + p * 2] * stride) / scale;
                    kp[p * 2 + 1] = (cy + k[i * 10 + p * 2 + 1] * stride) / scale;
                }
                raw.Add(new Raw(
                    (cx - b[i * 4] * stride) / scale, (cy - b[i * 4 + 1] * stride) / scale,
                    (cx + b[i * 4 + 2] * stride) / scale, (cy + b[i * 4 + 3] * stride) / scale, s[i], kp));
            }
        }

        var kept = new List<Raw>();
        foreach (var r in raw.OrderByDescending(r => r.Score))
            if (kept.All(o => Iou(o, r) < nmsIou)) kept.Add(r);

        var w = (float)originalWidth; var h = (float)originalHeight;
        return kept.Select(r =>
        {
            NormalizedPoint P(int n) => new(r.Kps[n * 2] / w, r.Kps[n * 2 + 1] / h);
            // The model's "left"/"right" follow the image, i.e. already ordered left→right on screen.
            var (le, re) = P(0).X <= P(1).X ? (P(0), P(1)) : (P(1), P(0));
            var (ml, mr) = P(3).X <= P(4).X ? (P(3), P(4)) : (P(4), P(3));
            var roll = (float)(Math.Atan2((re.Y - le.Y) * h, (re.X - le.X) * w) * 180 / Math.PI);
            return new DetectedFace
            {
                Bounds = new NormalizedRect(r.X1 / w, r.Y1 / h, (r.X2 - r.X1) / w, (r.Y2 - r.Y1) / h).Clamp(),
                Confidence = r.Score, Roll = roll,
                Landmarks = new FaceLandmarks { LeftEye = le, RightEye = re, Nose = P(2), MouthLeft = ml, MouthRight = mr }
            };
        }).ToList();
    }

    private static float Iou(Raw a, Raw b)
    {
        var ix = Math.Max(0, Math.Min(a.X2, b.X2) - Math.Max(a.X1, b.X1));
        var iy = Math.Max(0, Math.Min(a.Y2, b.Y2) - Math.Max(a.Y1, b.Y1));
        var inter = ix * iy;
        var union = (a.X2 - a.X1) * (a.Y2 - a.Y1) + (b.X2 - b.X1) * (b.Y2 - b.Y1) - inter;
        return union <= 0 ? 0 : inter / union;
    }
}
