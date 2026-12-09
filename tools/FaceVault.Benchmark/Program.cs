using System.Diagnostics;
using System.Text;
using FaceVault.App.Services;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using FaceVault.Core.Services;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace FaceVault.Benchmark;

/// <summary>
/// Compares face-recognition models on YOUR labelled photos. Same detector, same alignment, same crops for every model, so the only
/// thing that differs is the model.   dotnet run --project tools/FaceVault.Benchmark -- &lt;photos&gt; [options]   (see Resources/Docs/MODEL-BENCHMARK.md)
///   &lt;photos&gt;/&lt;Person Name&gt;/*.jpg      one folder per person (labelled mode, the real test)
///   --augment N                        &lt;photos&gt; is an unlabelled folder; each face is re-used with N synthetic variants (wiring check only)
/// </summary>
public static class Program
{
    sealed record Sample(string Label, string File, float[] Tensor);

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help") { Console.WriteLine(Usage); return args.Length == 0 ? 1 : 0; }
        var root = args[0];
        string Opt(string name, string def) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : def; }
        var repo = FindRepo();
        var modelsDir = Opt("--models-dir", Path.Combine(repo, "src", "FaceVault.App", "Resources", "Raw"));
        var detectorPath = Opt("--detector", Path.Combine(modelsDir, "face_detector.onnx"));
        var outPath = Opt("--out", "benchmark-report.md");
        var maxPer = int.Parse(Opt("--max-per-person", "40"));
        var augment = int.Parse(Opt("--augment", "0"));
        var wanted = Opt("--models", "all").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var probe = args.Contains("--probe-input");

        var specs = EmbeddingModels.All.Where(m => wanted.Contains("all") || wanted.Any(w => m.Id.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        if (probe) specs.AddRange(specs.Where(s => s.Input == InputScaling.Raw255).Select(s => s with { Id = s.Id + "-probe-signed", DisplayName = s.DisplayName + " [probe: signed input]", Input = InputScaling.SignedUnit }).ToList());
        if (specs.Count == 0) { Console.WriteLine("No model matched --models."); return 1; }
        if (!File.Exists(detectorPath)) { Console.WriteLine($"Detector not found: {detectorPath}"); return 1; }
        if (!Directory.Exists(root)) { Console.WriteLine($"Folder not found: {root}"); return 1; }

        Console.WriteLine("Detecting and aligning faces (the same detector and aligner for every model)...");
        var samples = await BuildSamplesAsync(root, detectorPath, maxPer, augment);
        var people = samples.Select(s => s.Label).Distinct().Count();
        Console.WriteLine($"{samples.Count} faces, {people} identities.");
        if (samples.Count < 10 || people < 2) { Console.WriteLine("Not enough faces/identities to compare models."); return 1; }

        var report = new StringBuilder();
        report.AppendLine($"# Face model benchmark\n\n{DateTime.Now:yyyy-MM-dd HH:mm}  ·  {samples.Count} faces  ·  {people} identities" + (augment > 0 ? $"  ·  **wiring check with {augment} synthetic variants per face: NOT an accuracy result**" : "") + "\n");
        if (augment == 0 && people < 20) report.AppendLine($"> Only {people} people: the tail numbers (FAR 0.01%) are noisy. Use 50+ people with 10+ photos each for a decision.\n");
        var results = new List<ModelResult>();
        foreach (var spec in specs)
        {
            var path = Path.Combine(modelsDir, spec.AssetName);
            if (!File.Exists(path)) { Console.WriteLine($"Skipping {spec.Id}: {path} not found."); continue; }
            Console.WriteLine($"Running {spec.DisplayName}...");
            results.Add(Evaluate(spec, path, samples));
        }
        report.Append(Metrics.Render(results));
        File.WriteAllText(outPath, report.ToString());
        Console.WriteLine(); Console.WriteLine(report.ToString());
        Console.WriteLine($"Written to {Path.GetFullPath(outPath)}");
        return 0;
    }

    static ModelResult Evaluate(EmbeddingModelSpec spec, string path, List<Sample> samples)
    {
        var sw = Stopwatch.StartNew();
        using var opts = new SessionOptions { GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL, IntraOpNumThreads = 2 };
        using var session = new InferenceSession(path, opts);
        var load = sw.Elapsed.TotalMilliseconds;
        var input = session.InputMetadata.Keys.First();
        var embs = new List<float[]>(samples.Count); var times = new List<double>(samples.Count);
        foreach (var s in samples)
        {
            var t = Stopwatch.StartNew();
            var tensor = new DenseTensor<float>(EmbeddingModels.ConvertInput(s.Tensor, spec.Input), [1, 3, 112, 112]);
            using var r = session.Run([NamedOnnxValue.CreateFromTensor(input, tensor)]);
            var v = r.First().AsEnumerable<float>().ToArray();
            VectorMath.Normalize(v);
            times.Add(t.Elapsed.TotalMilliseconds); embs.Add(v);
        }
        return Metrics.Compute(spec, samples.Select(s => s.Label).ToList(), embs, times, load, new FileInfo(path).Length);
    }

    static async Task<List<Sample>> BuildSamplesAsync(string root, string detectorPath, int maxPer, int augment)
    {
        using var detector = new ScrfdFaceDetector(() => File.ReadAllBytes(detectorPath));
        var prep = new SkiaFacePreprocessor();
        var list = new List<Sample>();
        var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".bmp" };
        var rng = new Random(7);

        if (augment > 0)
        {
            var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(f => exts.Contains(Path.GetExtension(f))).Take(200).ToList();
            var id = 0;
            foreach (var f in files)
            {
                var img = Load(f, 1600); if (img == null) continue;
                foreach (var face in await detector.DetectAsync(img, default))
                {
                    var crop = prep.Prepare(img, face); if (!crop.WasAligned) continue;
                    var label = "id" + id++;
                    list.Add(new Sample(label, f, crop.Tensor));
                    for (var k = 0; k < augment; k++) list.Add(new Sample(label, f, Augment(crop.Tensor, k, rng)));
                }
            }
            return list;
        }

        foreach (var dir in Directory.EnumerateDirectories(root).OrderBy(d => d))
        {
            var label = Path.GetFileName(dir);
            if (label.StartsWith('_') || label.StartsWith('.')) continue;
            var n = 0;
            foreach (var f in Directory.EnumerateFiles(dir).Where(f => exts.Contains(Path.GetExtension(f))).OrderBy(f => f).Take(maxPer * 2))
            {
                if (n >= maxPer) break;
                var img = Load(f, 1600); if (img == null) continue;
                var faces = await detector.DetectAsync(img, default);
                if (faces.Count == 0) continue;
                var main = faces.OrderByDescending(x => x.Bounds.Width * x.Bounds.Height).First();   // the labelled person is the biggest face
                var crop = prep.Prepare(img, main);
                if (!crop.WasAligned) continue;
                list.Add(new Sample(label, f, crop.Tensor)); n++;
            }
        }
        return list;
    }

    static float[] Augment(float[] t, int k, Random rng)
    {
        var o = new float[t.Length]; const int W = 112, H = 112; var plane = W * H;
        switch (k % 5)
        {
            case 0: for (var c = 0; c < 3; c++) for (var y = 0; y < H; y++) for (var x = 0; x < W; x++) o[c * plane + y * W + x] = t[c * plane + y * W + (W - 1 - x)]; break;   // mirror
            case 1: for (var i = 0; i < t.Length; i++) o[i] = Math.Clamp(t[i] + 0.25f, -1, 1); break;                                                                          // brighter
            case 2: for (var i = 0; i < t.Length; i++) o[i] = Math.Clamp(t[i] - 0.30f, -1, 1); break;                                                                          // darker
            case 3: for (var i = 0; i < t.Length; i++) o[i] = Math.Clamp(t[i] + (float)(rng.NextDouble() - 0.5) * 0.3f, -1, 1); break;                                           // noise
            default: for (var i = 0; i < t.Length; i++) o[i] = Math.Clamp(t[i] * 0.6f, -1, 1); break;                                                                          // low contrast
        }
        return o;
    }

    static ImageData? Load(string path, int maxEdge)
    {
        try
        {
            using var codec = SKCodec.Create(path); if (codec == null) return null;
            var origin = codec.EncodedOrigin;
            using var src = SKBitmap.Decode(codec); if (src == null) return null;
            using var oriented = Orient(src, origin);
            var scale = Math.Min(1f, (float)maxEdge / Math.Max(oriented.Width, oriented.Height));
            using var final = scale < 1f ? oriented.Resize(new SKImageInfo(Math.Max(1, (int)(oriented.Width * scale)), Math.Max(1, (int)(oriented.Height * scale))), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)) : oriented.Copy();
            using var image = SKImage.FromBitmap(final);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            return new ImageData { Jpeg = data.ToArray(), Width = final.Width, Height = final.Height };
        }
        catch { return null; }
    }

    static SKBitmap Orient(SKBitmap src, SKEncodedOrigin origin)
    {
        var (rot, swap) = origin switch
        {
            SKEncodedOrigin.BottomRight or SKEncodedOrigin.BottomLeft => (180, false),
            SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom => (90, true),
            SKEncodedOrigin.LeftBottom or SKEncodedOrigin.LeftTop => (270, true),
            _ => (0, false)
        };
        if (rot == 0) return src.Copy();
        var dst = new SKBitmap(swap ? src.Height : src.Width, swap ? src.Width : src.Height);
        using var canvas = new SKCanvas(dst);
        canvas.Translate(dst.Width / 2f, dst.Height / 2f); canvas.RotateDegrees(rot); canvas.Translate(-src.Width / 2f, -src.Height / 2f);
        canvas.DrawBitmap(src, 0, 0);
        return dst;
    }

    static string FindRepo()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "FaceVault.slnx"))) d = d.Parent;
        return d?.FullName ?? Directory.GetCurrentDirectory();
    }

    const string Usage = """
        FaceVault model benchmark
          dotnet run --project tools/FaceVault.Benchmark -c Release -- <photos> [options]

          <photos>                  folder with one sub-folder per person: <photos>/<Name>/*.jpg   (the real test)
          --models sface,insight    which models to run (matches ids; default all)
          --max-per-person 40       photos used per person
          --out report.md           where to write the Markdown report
          --models-dir <dir>        where the .onnx files are (default: the app's Resources/Raw)
          --detector <file>         SCRFD detector (default: <models-dir>/face_detector.onnx) - research baseline for the test only
          --augment N               <photos> is an UNLABELLED folder; every face gets N synthetic variants. Wiring check only, not accuracy
          --probe-input             also run Raw255 models with signed input, to prove the input scaling is right
        """;
}
