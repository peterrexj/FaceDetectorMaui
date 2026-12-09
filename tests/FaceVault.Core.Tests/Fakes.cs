using FaceVault.Core.Data;
using FaceVault.Core.Data.Entities;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;
using FaceVault.Core.Services;

namespace FaceVault.Core.Tests;

/// <summary>Photos are "identities": Id "p{n}_{who}" — the fake detector/embedder derive a deterministic vector from who.</summary>
public sealed class FakeLibrary(IEnumerable<string> ids) : IPhotoLibrary
{
    public List<string> Ids { get; } = ids.ToList();
    public HashSet<string> Broken { get; } = [];
    public Task<IReadOnlyList<PhotoFolder>> GetFoldersAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PhotoFolder>>([]);
    public Task<IReadOnlyList<string>> GetPhotoIdsInFolderAsync(string folderId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    public IReadOnlyCollection<string>? FolderFilter { get; set; }
    public Task<PhotoPermissionResult> RequestPermissionAsync() => Task.FromResult(PhotoPermissionResult.Granted);
    public Task<PhotoPermissionResult> CheckPermissionAsync() => Task.FromResult(PhotoPermissionResult.Granted);
    public async IAsyncEnumerable<DevicePhoto> GetPhotosAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var id in Ids.ToList())
            yield return new DevicePhoto { Id = id, FileName = id + ".jpg", Width = 1000, Height = 800, DateCreated = DateTime.UtcNow, DateModified = new DateTime(2024, 1, 1) };
        await Task.CompletedTask;
    }
    public Task<ImageData?> OpenPhotoAsync(string id, int max, CancellationToken ct = default)
    {
        if (Broken.Contains(id)) throw new IOException("corrupt");
        return Task.FromResult<ImageData?>(new ImageData { Jpeg = System.Text.Encoding.UTF8.GetBytes(id), Width = 1000, Height = 800 });
    }
}

public sealed class FakeDetector : IFaceDetector
{
    public Task<IReadOnlyList<DetectedFace>> DetectAsync(ImageData image, CancellationToken ct = default)
    {
        var id = System.Text.Encoding.UTF8.GetString(image.Jpeg);
        var people = id.Split('_').Skip(1).Where(s => s != "none").ToList();
        IReadOnlyList<DetectedFace> list = people.Select((_, i) => new DetectedFace { Bounds = new NormalizedRect(0.1f + i * 0.3f, 0.2f, 0.25f, 0.3f), Yaw = 0, Roll = 0 }).ToList();
        return Task.FromResult(list);
    }
}

public sealed class FakePreprocessor : IFacePreprocessor
{
    public int InputWidth => 8; public int InputHeight => 8;
    public FaceCrop Prepare(ImageData source, DetectedFace face)
    {
        var id = System.Text.Encoding.UTF8.GetString(source.Jpeg);
        var people = id.Split('_').Skip(1).ToList();
        var idx = (int)Math.Round((face.Bounds.X - 0.1f) / 0.3f);
        var who = people[idx];
        return new FaceCrop { Tensor = FakeEmbedder.VectorFor(who), Width = 1, Height = 1, Sharpness = 1f, ThumbnailJpeg = [1, 2, 3] };
    }
    public byte[]? CreateThumbnail(ImageData s, NormalizedRect b, int size) => [1];
}

public sealed class FakeEmbedder : IFaceEmbedder
{
    public const int Dim = 16;
    public int Dimensions => Dim; public string ModelVersion { get; set; } = "fake-1"; public bool IsAvailable { get; set; } = true;
    public static float[] VectorFor(string who)
    {
        var rng = new Random(who.GetHashCode() == 0 ? 1 : StableHash(who));
        var v = new float[Dim]; for (var i = 0; i < Dim; i++) v[i] = (float)(rng.NextDouble() - 0.5);
        // tiny deterministic jitter so same-person faces are similar but not identical
        VectorMath.Normalize(v); return v;
    }
    private static int StableHash(string s) { unchecked { var h = 17; foreach (var c in s) h = h * 31 + c; return h; } }
    public Task<float[]> GenerateEmbeddingAsync(FaceCrop crop, CancellationToken ct = default)
    {
        var rng = new Random(7); var v = (float[])crop.Tensor.Clone();
        for (var i = 0; i < v.Length; i++) v[i] += (float)(rng.NextDouble() - 0.5) * 0.02f;
        return Task.FromResult(v);
    }
}

public sealed class MemThumbs : IPhotoThumbnailStore
{
    public Dictionary<Guid, byte[]> Saved { get; } = [];
    public Task<string?> SaveFaceThumbnailAsync(Guid id, byte[] jpeg) { lock (Saved) Saved[id] = jpeg; return Task.FromResult<string?>("mem"); }
    public string? GetFaceThumbnailPath(Guid id) => Saved.ContainsKey(id) ? "mem" : null;
    public Task DeleteAllAsync() { Saved.Clear(); return Task.CompletedTask; }
}

public sealed class Harness : IDisposable
{
    public string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"fv-{Guid.NewGuid():N}.db");
    public FaceDatabase Db; public PhotoRepository Photos; public FaceRepository Faces; public PersonRepository Persons;
    public ScanJobRepository Jobs; public SettingsRepository Settings; public RecognitionOptions Options = new();
    public MergeHistoryRepository MergeHistory;
    public FakeEmbedder Embedder = new(); public FakeLibrary Library; public MemThumbs Thumbs = new();
    public PersonService People; public ScanCoordinator Scanner; public FreeTierService? Gate; public TogglePremium Premium = new();

    public Harness(IEnumerable<string> photoIds, bool free = false, FreeLimits? limits = null)
    {
        Db = new FaceDatabase(Path);
        Photos = new(Db); Faces = new(Db); Persons = new(Db); Jobs = new(Db); Settings = new(Db); MergeHistory = new(Db);
        Library = new FakeLibrary(photoIds);
        if (free) { Premium.IsPremium = false; Gate = new FreeTierService(Premium, Persons, Photos, Db, limits); }
        People = new PersonService(Faces, Persons, new FaceMatcher(Options), new DbscanClusterer(Options), Embedder, Options, MergeHistory, Gate);
        var proc = new FaceProcessingService(new FakeDetector(), new FakePreprocessor(), Embedder, Options);
        Scanner = new ScanCoordinator(Library, Photos, Faces, Persons, Jobs, Settings, proc, People, Thumbs, Embedder, Gate);
    }
    public async Task RunScanAsync() { await Scanner.StartAsync(); }
    public void Dispose() { foreach (var f in Directory.GetFiles(System.IO.Path.GetTempPath(), System.IO.Path.GetFileName(Path) + "*")) try { File.Delete(f); } catch { } }
}

public sealed class TogglePremium : IPremiumState
{
    public bool IsPremium { get; set { field = value; Changed?.Invoke(); } } = true;
    public event Action? Changed;
}
