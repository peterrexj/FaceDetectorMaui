using FaceVault.Core.Data.Entities;
using FaceVault.Core.Models;
using SQLite;

namespace FaceVault.Core.Data.Repositories;

public sealed class PhotoRepository(FaceDatabase db)
{
    public async Task<Dictionary<string, PhotoEntity>> GetAllAsync()
    {
        var c = await db.GetAsync();
        return (await c.Table<PhotoEntity>().ToListAsync()).ToDictionary(p => p.Id);
    }

    public async Task<PhotoEntity?> GetAsync(string id)
    {
        var c = await db.GetAsync();
        return await c.FindAsync<PhotoEntity>(id);
    }

    public async Task UpsertManyAsync(IEnumerable<PhotoEntity> photos)
    {
        var c = await db.GetAsync();
        await c.RunInTransactionAsync(t => { foreach (var p in photos) t.InsertOrReplace(p); });
    }

    public async Task UpsertAsync(PhotoEntity p) { var c = await db.GetAsync(); await c.InsertOrReplaceAsync(p); }

    public async Task<List<PhotoEntity>> GetPendingAsync(string scanVersion, bool includeFailed, int limit)
    {
        var c = await db.GetAsync();
        var failed = includeFailed ? (int)PhotoScanStatus.Failed : -1;
        return await c.QueryAsync<PhotoEntity>(
            "SELECT * FROM Photos WHERE ScanStatus = ? OR ScanStatus = ? OR ScanStatus = ? OR (ScanStatus = ? AND (ScanVersion IS NULL OR ScanVersion <> ?)) ORDER BY DateCreated DESC LIMIT ?",
            (int)PhotoScanStatus.Pending, (int)PhotoScanStatus.Stale, failed, (int)PhotoScanStatus.Scanned, scanVersion, limit);
    }

    /// <summary>"Retry failed": put failed photos back in the queue once, so each is tried one time per retry (not forever).</summary>
    public async Task<int> ResetFailedAsync()
    {
        var c = await db.GetAsync();
        return await c.ExecuteAsync("UPDATE Photos SET ScanStatus = ? WHERE ScanStatus = ?", (int)PhotoScanStatus.Pending, (int)PhotoScanStatus.Failed);
    }

    /// <summary>Why photos failed, most common first (for the scan summary).</summary>
    public async Task<List<FailureReason>> GetFailureReasonsAsync(int top = 3)
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<FailureReason>(
            "SELECT COALESCE(LastError, 'Unknown error') AS Reason, COUNT(*) AS Count FROM Photos WHERE ScanStatus = ? GROUP BY Reason ORDER BY Count DESC LIMIT ?",
            (int)PhotoScanStatus.Failed, top);
    }

    public async Task<int> CountAsync(PhotoScanStatus? status = null)
    {
        var c = await db.GetAsync();
        return status == null ? await c.Table<PhotoEntity>().CountAsync()
                              : await c.Table<PhotoEntity>().Where(p => p.ScanStatus == (int)status.Value).CountAsync();
    }

    public async Task<int> CountWithFacesAsync()
    {
        var c = await db.GetAsync();
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Photos WHERE FaceCount > 0");
    }

    public async Task RemoveAsync(IEnumerable<string> ids)
    {
        var c = await db.GetAsync();
        await c.RunInTransactionAsync(t =>
        {
            foreach (var id in ids)
            {
                t.Execute("DELETE FROM PersonFaces WHERE FaceId IN (SELECT Id FROM Faces WHERE PhotoId = ?)", id);
                t.Execute("DELETE FROM Faces WHERE PhotoId = ?", id);
                t.Execute("DELETE FROM Photos WHERE Id = ?", id);
            }
        });
    }

    public async Task MarkAllStaleAsync()
    {
        var c = await db.GetAsync();
        await c.ExecuteAsync("UPDATE Photos SET ScanStatus = ? WHERE ScanStatus = ?", (int)PhotoScanStatus.Stale, (int)PhotoScanStatus.Scanned);
    }

    public async Task<List<PhotoEntity>> GetPhotosForPersonAsync(Guid personId)
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<PhotoEntity>(
            "SELECT DISTINCT p.* FROM Photos p JOIN Faces f ON f.PhotoId = p.Id JOIN PersonFaces pf ON pf.FaceId = f.Id " +
            "WHERE pf.PersonId = ? AND pf.State <> ? ORDER BY p.DateCreated DESC", personId, (int)FaceAssignmentState.UserRejected);
    }

    public async Task<List<PhotoEntity>> GetPhotosWithAllPeopleAsync(IReadOnlyList<Guid> personIds)
    {
        var c = await db.GetAsync();
        var list = await GetPhotosForPersonAsync(personIds[0]);
        foreach (var id in personIds.Skip(1))
        {
            var ids = (await GetPhotosForPersonAsync(id)).Select(p => p.Id).ToHashSet();
            list = list.Where(p => ids.Contains(p.Id)).ToList();
        }
        return list;
    }

    /// <summary>Per photo: how many faces it has and how many of them the user has confirmed (named).</summary>
    public async Task<Dictionary<string, PhotoResolution>> GetResolutionAsync()
    {
        var c = await db.GetAsync();
        var rows = await c.QueryAsync<PhotoResolution>(
            "SELECT f.PhotoId AS PhotoId, COUNT(DISTINCT f.Id) AS Total, " +
            "COUNT(DISTINCT CASE WHEN pf.IsConfirmed = 1 AND pf.State <> ? THEN f.Id END) AS Resolved " +
            "FROM Faces f LEFT JOIN PersonFaces pf ON pf.FaceId = f.Id GROUP BY f.PhotoId", (int)FaceAssignmentState.UserRejected);
        return rows.ToDictionary(r => r.PhotoId);
    }

    public async Task<List<PhotoEntity>> GetPhotosWithFacesAsync(int limit, int offset, bool onlyNeedingTags = false)
    {
        var c = await db.GetAsync();
        if (!onlyNeedingTags)
            return await c.QueryAsync<PhotoEntity>("SELECT * FROM Photos WHERE FaceCount > 0 ORDER BY DateCreated DESC LIMIT ? OFFSET ?", limit, offset);
        // photos with at least one face the user hasn't named/confirmed yet
        return await c.QueryAsync<PhotoEntity>(
            "SELECT * FROM Photos p WHERE p.FaceCount > 0 AND EXISTS (SELECT 1 FROM Faces f WHERE f.PhotoId = p.Id AND NOT EXISTS " +
            "(SELECT 1 FROM PersonFaces pf WHERE pf.FaceId = f.Id AND pf.IsConfirmed = 1 AND pf.State <> ?)) " +
            "ORDER BY p.DateCreated DESC LIMIT ? OFFSET ?", (int)FaceAssignmentState.UserRejected, limit, offset);
    }

    private sealed class DateColumn { public DateTime DateCreated { get; set; } }

    /// <summary>Every date a photo (with faces) was taken on, for building the year/month/day browser. Light: one DateTime per photo, not full rows.</summary>
    public async Task<List<DateTime>> GetFaceDatesAsync()
    {
        var c = await db.GetAsync();
        var rows = await c.QueryAsync<DateColumn>("SELECT DateCreated FROM Photos WHERE FaceCount > 0");
        return rows.Select(r => r.DateCreated).ToList();
    }

    public async Task<List<PhotoEntity>> GetPhotosByDayAsync(DateTime day, int limit, int offset)
    {
        var c = await db.GetAsync();
        var start = day.Date; var end = start.AddDays(1);
        return await c.QueryAsync<PhotoEntity>(
            "SELECT * FROM Photos WHERE FaceCount > 0 AND DateCreated >= ? AND DateCreated < ? ORDER BY DateCreated DESC LIMIT ? OFFSET ?",
            start, end, limit, offset);
    }
}

public sealed class FaceRepository(FaceDatabase db)
{
    // Look-alike searches read every face's embedding. Reading 20-50k rows each time (after every name you give) is the slow part,
    // so the list is kept for a minute after last use, rebuilt when faces are added/replaced (or the row count changes, e.g. after a reset),
    // and the GC may still reclaim it under memory pressure.
    private WeakReference<List<FaceEntity>>? _weak;
    private List<FaceEntity>? _strong;
    private string? _cacheModel; private int _cacheCount = -1, _generation, _cacheGeneration = -1;
    private CancellationTokenSource? _expiry;
    private readonly SemaphoreSlim _cacheGate = new(1, 1);

    public async Task ReplaceForPhotoAsync(string photoId, IEnumerable<FaceEntity> faces)
    {
        var c = await db.GetAsync();
        await c.RunInTransactionAsync(t =>
        {
            t.Execute("DELETE FROM PersonFaces WHERE FaceId IN (SELECT Id FROM Faces WHERE PhotoId = ?)", photoId);
            t.Execute("DELETE FROM Faces WHERE PhotoId = ?", photoId);
            foreach (var f in faces) t.Insert(f);
        });
        Interlocked.Increment(ref _generation);
    }

    /// <summary>Insert faces without touching the ones already stored for the photo (and their names).</summary>
    public async Task AddAsync(IEnumerable<FaceEntity> faces)
    {
        var c = await db.GetAsync();
        await c.RunInTransactionAsync(t => { foreach (var f in faces) t.Insert(f); });
        Interlocked.Increment(ref _generation);
    }

    public async Task<FaceEntity?> GetAsync(Guid id) { var c = await db.GetAsync(); return await c.FindAsync<FaceEntity>(id); }

    public async Task<List<FaceEntity>> GetForPhotoAsync(string photoId)
    {
        var c = await db.GetAsync();
        return await c.Table<FaceEntity>().Where(f => f.PhotoId == photoId).ToListAsync();
    }

    public async Task<List<FaceEntity>> GetByIdsAsync(IEnumerable<Guid> ids)
    {
        var c = await db.GetAsync();
        var set = ids.ToHashSet();
        return (await c.Table<FaceEntity>().ToListAsync()).Where(f => set.Contains(f.Id)).ToList();
    }

    /// <summary>Faces with an embedding and no live assignment (not rejected-only), awaiting clustering.</summary>
    public async Task<List<FaceEntity>> GetUnassignedWithEmbeddingAsync(string modelVersion, float minQuality)
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<FaceEntity>(
            "SELECT * FROM Faces WHERE Embedding IS NOT NULL AND EmbeddingModelVersion = ? AND QualityScore >= ? " +
            "AND Id NOT IN (SELECT FaceId FROM PersonFaces WHERE State <> ?)", modelVersion, minQuality, (int)FaceAssignmentState.UserRejected);
    }

    /// <summary>Every face that has an embedding from the current model (used for look-alike search).</summary>
    public async Task<List<FaceEntity>> GetAllWithEmbeddingAsync(string modelVersion)
    {
        var c = await db.GetAsync();
        await _cacheGate.WaitAsync();
        try
        {
            var count = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Faces WHERE Embedding IS NOT NULL AND EmbeddingModelVersion = ?", modelVersion);
            if (_weak != null && _weak.TryGetTarget(out var cached) && _cacheModel == modelVersion && _cacheCount == count && _cacheGeneration == _generation)
            { KeepAlive(cached); return cached; }
            var gen = _generation;
            var list = await c.QueryAsync<FaceEntity>("SELECT * FROM Faces WHERE Embedding IS NOT NULL AND EmbeddingModelVersion = ?", modelVersion);
            _weak = new WeakReference<List<FaceEntity>>(list); _cacheModel = modelVersion; _cacheCount = list.Count; _cacheGeneration = gen;
            KeepAlive(list);
            return list;
        }
        finally { _cacheGate.Release(); }
    }

    private void KeepAlive(List<FaceEntity> list)
    {
        _strong = list;
        _expiry?.Cancel();
        var cts = _expiry = new CancellationTokenSource();
        _ = Task.Delay(TimeSpan.FromSeconds(60), cts.Token).ContinueWith(t => { if (!t.IsCanceled) _strong = null; }, TaskScheduler.Default);
    }

    /// <summary>Faces in OTHER photos whose box sits almost exactly where this one does (candidates for "the same picture imported twice").</summary>
    public async Task<List<FaceEntity>> GetNearBoxAsync(float x, float y, float width, string excludePhotoId)
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<FaceEntity>(
            "SELECT * FROM Faces WHERE PhotoId <> ? AND Embedding IS NOT NULL AND ABS(X - ?) < 0.03 AND ABS(Y - ?) < 0.03 AND ABS(Width - ?) < 0.03", excludePhotoId, x, y, width);
    }

    public async Task<int> CountAsync() { var c = await db.GetAsync(); return await c.Table<FaceEntity>().CountAsync(); }

    public async Task<int> CountUnassignedAsync()
    {
        var c = await db.GetAsync();
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Faces WHERE Id NOT IN (SELECT FaceId FROM PersonFaces WHERE State <> ?)", (int)FaceAssignmentState.UserRejected);
    }

    /// <summary>Faces that aren't part of any person yet (no look-alike found), best quality first.</summary>
    public async Task<List<FaceEntity>> GetUnassignedAsync(int limit = 300, int offset = 0)
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<FaceEntity>(
            "SELECT * FROM Faces WHERE Id NOT IN (SELECT FaceId FROM PersonFaces WHERE State <> ?) ORDER BY QualityScore DESC, Id LIMIT ? OFFSET ?",
            (int)FaceAssignmentState.UserRejected, limit, offset);
    }

    /// <summary>Faces the user said are NOT this person (so they can be put back).</summary>
    public async Task<List<FaceEntity>> GetRejectedForPersonAsync(Guid personId)
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<FaceEntity>(
            "SELECT f.* FROM Faces f JOIN PersonFaces pf ON pf.FaceId = f.Id WHERE pf.PersonId = ? AND pf.State = ? ORDER BY f.QualityScore DESC",
            personId, (int)FaceAssignmentState.UserRejected);
    }

    public async Task<List<FaceEntity>> GetForPersonAsync(Guid personId, bool includeRejected = false)
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<FaceEntity>(
            "SELECT f.* FROM Faces f JOIN PersonFaces pf ON pf.FaceId = f.Id WHERE pf.PersonId = ? AND pf.State <> ? ORDER BY f.QualityScore DESC",
            personId, includeRejected ? -1 : (int)FaceAssignmentState.UserRejected);
    }
}

public sealed class PersonRepository(FaceDatabase db)
{
    public async Task<List<PersonEntity>> GetAllAsync() { var c = await db.GetAsync(); return await c.Table<PersonEntity>().ToListAsync(); }
    public async Task<PersonEntity?> GetAsync(Guid id) { var c = await db.GetAsync(); return await c.FindAsync<PersonEntity>(id); }
    public async Task UpsertAsync(PersonEntity p) { var c = await db.GetAsync(); await c.InsertOrReplaceAsync(p); }

    public async Task DeleteAsync(Guid id)
    {
        var c = await db.GetAsync();
        await c.RunInTransactionAsync(t =>
        {
            // Keep rejection rows: "not this person" must survive deleting an empty person? No — person is gone, so drop all.
            t.Execute("DELETE FROM PersonFaces WHERE PersonId = ?", id);
            t.Execute("DELETE FROM Persons WHERE Id = ?", id);
        });
    }

    public async Task<List<PersonFaceEntity>> GetLinksAsync(Guid personId)
    {
        var c = await db.GetAsync();
        return await c.Table<PersonFaceEntity>().Where(l => l.PersonId == personId).ToListAsync();
    }

    public async Task<PersonFaceEntity?> GetLinkAsync(Guid personId, Guid faceId)
    {
        var c = await db.GetAsync();
        return await c.FindAsync<PersonFaceEntity>(PersonFaceEntity.MakeKey(personId, faceId));
    }

    public async Task SaveLinkAsync(PersonFaceEntity l) { var c = await db.GetAsync(); await c.InsertOrReplaceAsync(l); }
    public async Task SaveLinksAsync(IEnumerable<PersonFaceEntity> links)
    {
        var c = await db.GetAsync();
        await c.RunInTransactionAsync(t => { foreach (var l in links) t.InsertOrReplace(l); });
    }

    /// <summary>Delete and add links in ONE transaction (bulk accept / undo must never leave a half-moved state).</summary>
    public async Task ApplyLinkChangesAsync(IEnumerable<PersonFaceEntity> remove, IEnumerable<PersonFaceEntity> add)
    {
        var c = await db.GetAsync();
        await c.RunInTransactionAsync(t =>
        {
            foreach (var l in remove) t.Delete<PersonFaceEntity>(l.Key);
            foreach (var l in add) t.InsertOrReplace(l);
        });
    }

    /// <summary>Who each face currently belongs to (live links only), so a search can tell "unassigned" from "in someone else's group".</summary>
    public async Task<List<FaceOwnerRow>> GetLiveFaceOwnersAsync()
        => await (await db.GetAsync()).QueryAsync<FaceOwnerRow>(
            "SELECT pf.FaceId AS FaceId, pf.PersonId AS PersonId, p.DisplayName AS Name, pf.IsConfirmed AS IsConfirmed, p.IsIgnored AS IsIgnored " +
            "FROM PersonFaces pf JOIN Persons p ON p.Id = pf.PersonId WHERE pf.State <> ?", (int)FaceAssignmentState.UserRejected);

    public async Task DeleteLinkAsync(Guid personId, Guid faceId)
    {
        var c = await db.GetAsync();
        await c.DeleteAsync<PersonFaceEntity>(PersonFaceEntity.MakeKey(personId, faceId));
    }

    /// <summary>Live (non-rejected) link for a face, if any.</summary>
    public async Task<PersonFaceEntity?> GetActiveLinkForFaceAsync(Guid faceId)
    {
        var c = await db.GetAsync();
        return await c.Table<PersonFaceEntity>().Where(l => l.FaceId == faceId && l.State != (int)FaceAssignmentState.UserRejected).FirstOrDefaultAsync();
    }

    /// <summary>Faces the user has confirmed as someone (these are settled and never offered as look-alikes).</summary>
    public async Task<HashSet<Guid>> GetConfirmedFaceIdsAsync()
    {
        var c = await db.GetAsync();
        var rows = await c.QueryAsync<FaceIdRow>("SELECT FaceId FROM PersonFaces WHERE IsConfirmed = 1 AND State <> ?", (int)FaceAssignmentState.UserRejected);
        return rows.Select(r => r.FaceId).ToHashSet();
    }

    /// <summary>Faces currently linked (any state but rejected) to a NAMED person: these already carry someone's name.</summary>
    public async Task<HashSet<Guid>> GetFaceIdsLinkedToNamedAsync()
    {
        var c = await db.GetAsync();
        var rows = await c.QueryAsync<FaceIdRow>(
            "SELECT pf.FaceId AS FaceId FROM PersonFaces pf JOIN Persons p ON p.Id = pf.PersonId WHERE p.IsNamed = 1 AND pf.State <> ?", (int)FaceAssignmentState.UserRejected);
        return rows.Select(r => r.FaceId).ToHashSet();
    }

    /// <summary>Automatic / suggested links to named people that the user hasn't confirmed yet.</summary>
    public async Task<List<PendingMatchRow>> GetPendingMatchesAsync()
        => await (await db.GetAsync()).QueryAsync<PendingMatchRow>(
            "SELECT pf.PersonId AS PersonId, pf.FaceId AS FaceId, f.PhotoId AS PhotoId, pf.Confidence AS Confidence, p.DisplayName AS Name, p.RepresentativeFaceId AS RepresentativeFaceId " +
            "FROM PersonFaces pf JOIN Persons p ON p.Id = pf.PersonId JOIN Faces f ON f.Id = pf.FaceId " +
            "WHERE p.IsNamed = 1 AND p.IsIgnored = 0 AND pf.IsConfirmed = 0 AND pf.State IN (?, ?)", (int)FaceAssignmentState.PossibleMatch, (int)FaceAssignmentState.AutomaticMatch);

    /// <summary>(photo, person) pairs the user has confirmed - a person only appears once per photo.</summary>
    public async Task<HashSet<(string PhotoId, Guid PersonId)>> GetConfirmedPhotoPeopleAsync()
    {
        var rows = await (await db.GetAsync()).QueryAsync<PhotoPersonRow>(
            "SELECT f.PhotoId AS PhotoId, pf.PersonId AS PersonId FROM PersonFaces pf JOIN Faces f ON f.Id = pf.FaceId WHERE pf.IsConfirmed = 1 AND pf.State <> ?", (int)FaceAssignmentState.UserRejected);
        return rows.Select(r => (r.PhotoId, r.PersonId)).ToHashSet();
    }

    public async Task<HashSet<Guid>> GetRejectedFaceIdsAsync(Guid personId)
    {
        var c = await db.GetAsync();
        var rows = await c.Table<PersonFaceEntity>().Where(l => l.PersonId == personId && l.State == (int)FaceAssignmentState.UserRejected).ToListAsync();
        return rows.Select(r => r.FaceId).ToHashSet();
    }

    /// <summary>People with their counts. By default only the ones being tracked; pass <paramref name="ignored"/> = true for the "stopped tracking" list.</summary>
    public async Task<List<PersonSummary>> GetSummariesAsync(bool ignored = false)
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<PersonSummary>(
            "SELECT p.Id AS Id, p.DisplayName AS DisplayName, p.IsNamed AS IsNamed, p.RepresentativeFaceId AS RepresentativeFaceId, " +
            "COUNT(DISTINCT f.PhotoId) AS PhotoCount, COUNT(f.Id) AS FaceCount " +
            "FROM Persons p LEFT JOIN PersonFaces pf ON pf.PersonId = p.Id AND pf.State <> ? " +
            "LEFT JOIN Faces f ON f.Id = pf.FaceId WHERE p.IsIgnored = ? GROUP BY p.Id ORDER BY p.IsNamed DESC, PhotoCount DESC", (int)FaceAssignmentState.UserRejected, ignored ? 1 : 0);
    }

    public async Task<int> CountAsync() { var c = await db.GetAsync(); return await c.Table<PersonEntity>().CountAsync(); }
}

public sealed class FailureReason { public string Reason { get; set; } = ""; public int Count { get; set; } }
public sealed class FaceOwnerRow { public Guid FaceId { get; set; } public Guid PersonId { get; set; } public string? Name { get; set; } public bool IsConfirmed { get; set; } public bool IsIgnored { get; set; } }
public sealed class FaceIdRow { public Guid FaceId { get; set; } }
public sealed class PhotoPersonRow { public string PhotoId { get; set; } = ""; public Guid PersonId { get; set; } }
public sealed class PendingMatchRow
{
    public Guid PersonId { get; set; }
    public Guid FaceId { get; set; }
    public string PhotoId { get; set; } = "";
    public float Confidence { get; set; }
    public string? Name { get; set; }
    public Guid? RepresentativeFaceId { get; set; }
}

public sealed class PhotoResolution
{
    public string PhotoId { get; set; } = "";
    public int Total { get; set; }
    public int Resolved { get; set; }
}

public sealed class PersonSummary
{
    public Guid Id { get; set; }
    public string? DisplayName { get; set; }
    public bool IsNamed { get; set; }
    public Guid? RepresentativeFaceId { get; set; }
    public int PhotoCount { get; set; }
    public int FaceCount { get; set; }
}

public sealed class ScanJobRepository(FaceDatabase db)
{
    public async Task SaveAsync(ScanJobEntity j) { var c = await db.GetAsync(); await c.InsertOrReplaceAsync(j); }

    public async Task<ScanJobEntity?> GetLatestAsync()
    {
        var c = await db.GetAsync();
        return await c.Table<ScanJobEntity>().OrderByDescending(j => j.StartedAt).FirstOrDefaultAsync();
    }

    /// <summary>Jobs left Running by a killed process become Paused so they can resume.</summary>
    public async Task RecoverInterruptedAsync()
    {
        var c = await db.GetAsync();
        await c.ExecuteAsync("UPDATE ScanJobs SET State = ? WHERE State = ?", (int)ScanState.Paused, (int)ScanState.Running);
    }
}

public sealed class SettingsRepository(FaceDatabase db)
{
    public async Task<string?> GetAsync(string key)
    {
        var c = await db.GetAsync();
        return (await c.FindAsync<SettingEntity>(key))?.Value;
    }

    public async Task SetAsync(string key, string? value)
    {
        var c = await db.GetAsync();
        await c.InsertOrReplaceAsync(new SettingEntity { Key = key, Value = value });
    }

    public async Task<float> GetFloatAsync(string key, float fallback)
        => float.TryParse(await GetAsync(key), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;

    public Task SetFloatAsync(string key, float v) => SetAsync(key, v.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
