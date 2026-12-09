using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace FaceVault.App.Services;

/// <summary>On-device face embedding via ONNX Runtime. Which model (file, input scaling, version) comes from the <see cref="EmbeddingModelSpec"/>;
/// the model ships inside the app package.</summary>
public sealed class OnnxFaceEmbedder(EmbeddingModelSpec spec) : IFaceEmbedder, IDisposable
{
    public EmbeddingModelSpec Spec => spec;
    private readonly object _initLock = new();
    private InferenceSession? _session;
    private string? _inputName;
    private bool _failed;

    public int Dimensions { get; private set; } = spec.Dimensions;
    public string ModelVersion => spec.ModelVersion;
    public bool IsAvailable { get { EnsureSession(); return _session != null; } }

    private void EnsureSession()
    {
        if (_session != null || _failed) return;
        lock (_initLock)
        {
            if (_session != null || _failed) return;
            try
            {
                using var stream = FileSystem.OpenAppPackageFileAsync(spec.AssetName).GetAwaiter().GetResult();
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                using var opts = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL, IntraOpNumThreads = 2 };
                _session = new InferenceSession(ms.ToArray(), opts);
                _inputName = _session.InputMetadata.Keys.First();
            }
            catch (Exception ex)
            {
                _failed = true;
                System.Diagnostics.Debug.WriteLine($"Embedding model {spec.Id} unavailable: {ex.GetType().Name}");
            }
        }
    }

    public Task<float[]> GenerateEmbeddingAsync(FaceCrop crop, CancellationToken ct = default)
    {
        EnsureSession();
        if (_session == null) throw new InvalidOperationException("Embedding model not loaded.");
        return Task.Run(() =>
        {
            var tensor = new DenseTensor<float>(EmbeddingModels.ConvertInput(crop.Tensor, spec.Input), [1, 3, crop.Height, crop.Width]);
            using var results = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName!, tensor)]);
            var output = results.First().AsEnumerable<float>().ToArray();
            Dimensions = output.Length;
            return output;
        }, ct);
    }

    public void Dispose() => _session?.Dispose();
}
