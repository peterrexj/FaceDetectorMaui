using FaceVault.Core.Detection;
using FaceVault.Core.Models;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace FaceVault.App.Services;

/// <summary>
/// Face detection with InsightFace's SCRFD (det_500m) through ONNX Runtime — returns boxes plus the five landmarks
/// ArcFace alignment needs. Used on platforms without a native detector (Windows). The model ships in the app package.
/// </summary>
public sealed class ScrfdFaceDetector : IDisposable
{
    public const string ModelAsset = "face_detector.onnx";
    public const int InputSize = 640;

    private readonly Func<byte[]> _modelLoader;
    private readonly object _lock = new();
    private InferenceSession? _session;
    private string? _inputName;
    private string[]? _outputNames;

    public ScrfdFaceDetector(Func<byte[]> modelLoader) => _modelLoader = modelLoader;

#if !BENCHMARK
    public static byte[] LoadPackagedModel()
    {
        using var stream = FileSystem.OpenAppPackageFileAsync(ModelAsset).GetAwaiter().GetResult();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
#endif

    private InferenceSession Session()
    {
        if (_session != null) return _session;
        lock (_lock)
        {
            if (_session != null) return _session;
            using var opts = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL, IntraOpNumThreads = 2 };
            var s = new InferenceSession(_modelLoader(), opts);
            _inputName = s.InputMetadata.Keys.First();
            // Outputs are 3 score tensors, then 3 box tensors, then 3 landmark tensors — recognise them by width, not by name.
            _outputNames = s.OutputMetadata.Keys.ToArray();
            return _session = s;
        }
    }

    public Task<IReadOnlyList<DetectedFace>> DetectAsync(ImageData image, CancellationToken ct) => Task.Run<IReadOnlyList<DetectedFace>>(() =>
    {
        using var bmp = SKBitmap.Decode(image.Jpeg);
        if (bmp == null) return [];
        var session = Session();

        // Letterbox: scale the long edge to 640, pin to the top-left, pad the rest with the mean colour (→ 0 after normalising).
        var scale = (float)InputSize / Math.Max(bmp.Width, bmp.Height);
        var rw = Math.Max(1, (int)Math.Round(bmp.Width * scale)); var rh = Math.Max(1, (int)Math.Round(bmp.Height * scale));
        using var resized = bmp.Resize(new SKImageInfo(rw, rh, SKColorType.Rgba8888, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        if (resized == null) return [];

        var data = new float[3 * InputSize * InputSize];   // zero = mean colour
        var plane = InputSize * InputSize;
        var px = resized.Pixels;
        for (var y = 0; y < rh; y++)
            for (var x = 0; x < rw; x++)
            {
                var c = px[y * rw + x]; var o = y * InputSize + x;
                data[o] = (c.Red - 127.5f) / 128f;
                data[plane + o] = (c.Green - 127.5f) / 128f;
                data[2 * plane + o] = (c.Blue - 127.5f) / 128f;
            }

        var tensor = new DenseTensor<float>(data, [1, 3, InputSize, InputSize]);
        using var results = session.Run([NamedOnnxValue.CreateFromTensor(_inputName!, tensor)]);

        var scores = new List<float[]>(); var boxes = new List<float[]>(); var kps = new List<float[]>();
        foreach (var r in results)
        {
            var t = r.AsTensor<float>();
            var width = t.Dimensions[^1];
            var arr = t.ToArray();
            (width == 1 ? scores : width == 4 ? boxes : kps).Add(arr);
        }
        if (scores.Count != 3 || boxes.Count != 3 || kps.Count != 3) return [];
        return ScrfdDecoder.Decode(scores, boxes, kps, InputSize, scale, bmp.Width, bmp.Height);
    }, ct);

    public void Dispose() => _session?.Dispose();
}
