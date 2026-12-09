using System.Diagnostics;
using System.Threading.Channels;
using FaceVault.Core.Data;
using FaceVault.Core.Data.Entities;
using FaceVault.Core.Data.Repositories;
using FaceVault.Core.Interfaces;
using FaceVault.Core.Models;

namespace FaceVault.Core.Services;

/// <summary>
/// Incremental, checkpointed, pausable scan. Bounded pipeline: reader → processor → writer.
/// Every photo commits individually, so a killed process resumes where it stopped.
/// </summary>
public sealed class ScanCoordinator(
    IPhotoLibrary library, PhotoRepository photos, FaceRepository faces, PersonRepository persons,
    ScanJobRepository jobs, SettingsRepository settings, FaceProcessingService processing,
    PersonService personService, IPhotoThumbnailStore thumbnails, IFaceEmbedder embedder, FreeTierService? gate = null)
{
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private TaskCompletionSource _resume = NewOpenGate();
    private volatile bool _paused;
    private Task? _running;
    private ScanProgress _progress = new(0, 0, 0, 0, 0, 0, ScanState.Pending);

    public int MaxImageLongEdge { get; set; } = 1600;
    public int BatchSize { get; set; } = 100;
    public bool RetryFailed { get; set; }
    public ScanProgress Progress => _progress;
    public bool IsRunning => _running is { IsCompleted: false };

    public event Action<ScanProgress>? ProgressChanged;

    private static TaskCompletionSource NewOpenGate()
    {
        var t = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        t.SetResult();
        return t;
    }

    public static (int queue, int degree) ModeSettings(ScanMode m) => m switch
    {
        ScanMode.Fast => (8, 2),
        ScanMode.BatterySaver => (1, 1),
        _ => (3, 1)
    };

    public void Pause()
    {
        if (!IsRunning || _paused) return;
        lock (_lock) { _paused = true; _resume = new(TaskCreationOptions.RunContinuationsAsynchronously); }
        Publish(_progress with { State = ScanState.Paused });
    }

    public void Resume()
    {
        if (!_paused) return;
        lock (_lock) { _paused = false; _resume.TrySetResult(); }
        Publish(_progress with { State = ScanState.Running });
    }

    public void Cancel()
    {
        _cts?.Cancel();
        lock (_lock) { _paused = false; _resume.TrySetResult(); }
    }

    /// <summary>Starts (or resumes) a scan. Returns immediately; observe ProgressChanged.</summary>
    public Task StartAsync(ScanMode mode = ScanMode.Balanced)
    {
        if (IsRunning) return _running!;
        _cts = new CancellationTokenSource();
        _running = Task.Run(() => RunAsync(mode, _cts.Token));
        return _running;
    }

    /// <summary>Reconcile device library with the database (new/changed/removed photos).</summary>
    public async Task<int> SyncLibraryAsync(CancellationToken ct)
    {
        var known = await photos.GetAllAsync();
        var seen = new HashSet<string>();
        var batch = new List<PhotoEntity>();
        var added = 0;
        await foreach (var p in library.GetPhotosAsync(ct))
        {
            seen.Add(p.Id);
            var fingerprint = $"{p.DateModified.Ticks}:{p.Width}x{p.Height}";
            if (known.TryGetValue(p.Id, out var existing))
            {
                if (existing.ContentFingerprint == fingerprint) continue;
                existing.ContentFingerprint = fingerprint;
                existing.ScanStatus = (int)PhotoScanStatus.Stale;
                existing.Width = p.Width; existing.Height = p.Height; existing.DateModified = p.DateModified;
                batch.Add(existing);
            }
            else
            {
                batch.Add(new PhotoEntity
                {
                    Id = p.Id, FileName = p.FileName, Width = p.Width, Height = p.Height,
                    DateCreated = p.DateCreated, DateModified = p.DateModified,
                    ScanStatus = (int)PhotoScanStatus.Pending, ContentFingerprint = fingerprint
                });
                added++;
            }
            if (batch.Count >= 500) { await photos.UpsertManyAsync(batch); batch.Clear(); }
        }
        if (batch.Count > 0) await photos.UpsertManyAsync(batch);

        // Under iOS limited access the visible set can shrink; only drop assets once fully enumerated.
        // With a folder filter the enumeration is deliberately partial: photos outside it are not "gone".
        if (!ct.IsCancellationRequested && library.FolderFilter == null)
        {
            // photos the user opened by hand ("picked:…") never appear in the device enumeration; they are not "gone"
            var gone = known.Keys.Where(k => !seen.Contains(k) && !k.StartsWith("picked:")).ToList();
            if (gone.Count > 0) await photos.RemoveAsync(gone);
        }
        return added;
    }

    private async Task RunAsync(ScanMode mode, CancellationToken ct)
    {
        var job = new ScanJobEntity { Id = Guid.NewGuid(), StartedAt = DateTime.UtcNow, State = (int)ScanState.Running };
        var sw = Stopwatch.StartNew();
        long lastPublish = 0; int processed = 0, failed = 0, facesFound = 0, embedded = 0; var limitReached = false;
        try
        {
            personService.UseScanCache(true);
            await jobs.RecoverInterruptedAsync();
            await jobs.SaveAsync(job);

            // Model changed since last run → mark stale and reprocess gradually (plan §79).
            var lastModel = await settings.GetAsync(SettingKeys.EmbeddingModelVersion);
            if (embedder.IsAvailable && lastModel != embedder.ModelVersion)
            {
                if (lastModel != null) await photos.MarkAllStaleAsync();
                await settings.SetAsync(SettingKeys.EmbeddingModelVersion, embedder.ModelVersion);
            }

            // A retry gives every failed photo one more attempt in this run (otherwise ones that fail again would be picked up forever).
            if (RetryFailed) await photos.ResetFailedAsync();
            Publish(new ScanProgress(0, 0, 0, 0, 0, 0, ScanState.Running, "Reading library…"));
            await SyncLibraryAsync(ct);

            var total = await photos.CountAsync();
            var alreadyDone = await photos.CountAsync(PhotoScanStatus.Scanned);
            var pendingTotal = Math.Max(0, total - alreadyDone - await photos.CountAsync(PhotoScanStatus.Failed));
            var startFaces = await faces.CountAsync();
            var (queueSize, _) = ModeSettings(mode);
            var peopleCount = await persons.CountAsync();

            while (!ct.IsCancellationRequested)
            {
                personService.InvalidatePrototypes();
                // Free version: stop once the photo allowance is used up.
                var allowance = gate == null ? int.MaxValue : await gate.ScanAllowanceAsync();
                if (allowance <= 0)
                {
                    limitReached = (await photos.GetPendingAsync(PipelineVersions.ScanVersion, false, 1)).Count > 0;
                    break;
                }
                var batch = await photos.GetPendingAsync(PipelineVersions.ScanVersion, false, Math.Min(BatchSize, allowance));
                if (batch.Count == 0) break;

                var toProcess = Channel.CreateBounded<(PhotoEntity photo, ImageData? image, string? error)>(queueSize);
                var toWrite = Channel.CreateBounded<(PhotoEntity photo, ProcessedPhoto? result, string? error)>(queueSize);

                var reader = Task.Run(async () =>
                {
                    try
                    {
                        foreach (var p in batch)
                        {
                            await _resume.Task.WaitAsync(ct);
                            ct.ThrowIfCancellationRequested();
                            ImageData? img = null; string? err = null;
                            try { img = await library.OpenPhotoAsync(p.Id, MaxImageLongEdge, ct); if (img == null) err = "Asset unavailable"; }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex) { err = ex.GetType().Name + ": " + ex.Message; }
                            await toProcess.Writer.WriteAsync((p, img, err), ct);
                        }
                    }
                    finally { toProcess.Writer.TryComplete(); }
                }, ct);

                var detector = Task.Run(async () =>
                {
                    try
                    {
                        await foreach (var (p, img, err) in toProcess.Reader.ReadAllAsync(ct))
                        {
                            await _resume.Task.WaitAsync(ct);
                            ProcessedPhoto? res = null; var e = err;
                            if (img != null)
                            {
                                try { res = await processing.ProcessAsync(img, p.Id, ct); }
                                catch (OperationCanceledException) { throw; }
                                catch (Exception ex) { e = ex.GetType().Name + ": " + ex.Message; }
                            }
                            await toWrite.Writer.WriteAsync((p, res, e), ct);
                        }
                    }
                    finally { toWrite.Writer.TryComplete(); }
                }, ct);

                var writer = Task.Run(async () =>
                {
                    await foreach (var (p, res, err) in toWrite.Reader.ReadAllAsync(ct))
                    {
                        if (res == null)
                        {
                            p.ScanStatus = (int)PhotoScanStatus.Failed; p.LastError = err; p.LastScanned = DateTime.UtcNow;
                            await photos.UpsertAsync(p);
                            failed++;
                        }
                        else
                        {
                            var entities = res.Faces.Select(f => f.Entity).ToList();
                            await faces.ReplaceForPhotoAsync(p.Id, entities);
                            foreach (var f in res.Faces)
                                if (f.Thumbnail != null) await thumbnails.SaveFaceThumbnailAsync(f.Entity.Id, f.Thumbnail);
                            p.ScanStatus = (int)PhotoScanStatus.Scanned; p.LastError = null; p.LastScanned = DateTime.UtcNow;
                            p.ScanVersion = PipelineVersions.ScanVersion; p.FaceCount = entities.Count;
                            await photos.UpsertAsync(p);          // checkpoint: one photo = one commit
                            facesFound += entities.Count;
                            embedded += entities.Count(e => e.Embedding != null);
                            if (entities.Count > 0) await personService.AssignToExistingAsync(entities, ct);
                        }
                        processed++;
                        job.PhotosProcessed = processed; job.FacesDetected = facesFound; job.FacesEmbedded = embedded; job.Failures = failed;
                        if (processed % 20 == 0)
                        {
                            await jobs.SaveAsync(job);
                            peopleCount = await persons.CountAsync();
                        }
                        if (processed % 3 == 0 || sw.ElapsedMilliseconds - lastPublish > 500)
                        {
                        lastPublish = sw.ElapsedMilliseconds;
                        Publish(new ScanProgress(Math.Max(pendingTotal, processed), processed, failed, facesFound,
                            peopleCount, processed / Math.Max(0.001, sw.Elapsed.TotalSeconds),
                            _paused ? ScanState.Paused : ScanState.Running, p.FileName));
                        }
                    }
                }, ct);

                await Task.WhenAll(reader, detector, writer);

                // Cluster asynchronously from detection, once per batch (plan §55).
                Publish(_progress with { Phase = "Grouping similar faces into people…", CurrentPhoto = null });
                await personService.ClusterUnassignedAsync(ct);
                peopleCount = await persons.CountAsync();
                if (batch.All(b => b.ScanStatus == (int)PhotoScanStatus.Failed) && !RetryFailed) { /* nothing more pending */ }
            }

            if (!ct.IsCancellationRequested)
            {
                Publish(_progress with { Phase = "Final check: matching leftover faces to people…", CurrentPhoto = null });
                await personService.ClusterUnassignedAsync(CancellationToken.None);
            }
            job.State = ct.IsCancellationRequested ? (int)ScanState.Cancelled : (int)ScanState.Completed;
        }
        catch (OperationCanceledException) { job.State = (int)ScanState.Cancelled; }
        catch (Exception ex)
        {
            job.State = (int)ScanState.Failed;
            Publish(_progress with { State = ScanState.Failed, CurrentPhoto = ex.Message });
        }
        finally
        {
            job.CompletedAt = DateTime.UtcNow; job.PhotosProcessed = processed; job.Failures = failed;
            try { await jobs.SaveAsync(job); } catch { /* best effort */ }
            personService.UseScanCache(false);
            _paused = false;
            lock (_lock) _resume.TrySetResult();
            var peopleNow = 0; try { peopleNow = await persons.CountAsync(); } catch { }
            Publish(_progress with
            {
                State = (ScanState)job.State, PeopleDiscovered = peopleNow, PhotosProcessed = processed,
                PhotosFailed = failed, FacesFound = facesFound, CurrentPhoto = null, Phase = null, LimitReached = limitReached
            });
        }
    }

    private void Publish(ScanProgress p) { _progress = p; ProgressChanged?.Invoke(p); }
}
