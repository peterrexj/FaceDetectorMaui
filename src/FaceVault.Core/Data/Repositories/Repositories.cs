using FaceVault.Core.Data.Entities;
using FaceVault.Core.Models;
using SQLite;

namespace FaceVault.Core.Data.Repositories;

/// <summary>How the Photos grid can be filtered by tagging progress.</summary>
public enum PhotoTagFilter { All, NeedsTagging, Tagged }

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
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Photos WHERE FaceCount > 0" + db.Scope("Id"));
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
            "WHERE pf.PersonId = ? AND pf.State <> ? " + db.Scope("p.Id") + "ORDER BY p.DateCreated DESC", personId, (int)FaceAssignmentState.UserRejected);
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
            "FROM Faces f LEFT JOIN PersonFaces pf ON pf.FaceId = f.Id " + db.Scope("f.PhotoId", "WHERE") + "GROUP BY f.PhotoId", (int)FaceAssignmentState.UserRejected);
        return rows.ToDictionary(r => r.PhotoId);
    }

    public async Task<List<PhotoEntity>> GetPhotosWithFacesAsync(int limit, int offset, PhotoTagFilter filter = PhotoTagFilter.All)
    {
        var c = await db.GetAsync();
        if (filter == PhotoTagFilter.All)
            return await c.QueryAsync<PhotoEntity>("SELECT * FROM Photos WHERE FaceCount > 0" + db.Scope("Id") + "ORDER BY DateCreated DESC LIMIT ? OFFSET ?", limit, offset);
        // a face in the photo the user hasn't named/confirmed yet
        var hasUnconfirmedFace = "EXISTS (SELECT 1 FROM Faces f WHERE f.PhotoId = p.Id AND NOT EXISTS " +
            "(SELECT 1 FROM PersonFaces pf WHERE pf.FaceId = f.Id AND pf.IsConfirmed = 1 AND pf.State <> ?))";
        var not = filter == PhotoTagFilter.Tagged ? "NOT " : "";
        return await c.QueryAsync<PhotoEntity>(
            $"SELECT * FROM Photos p WHERE p.FaceCount > 0 AND {not}{hasUnconfirmedFace} " + db.Scope("p.Id") +
            "ORDER BY p.DateCreated DESC LIMIT ? OFFSET ?", (int)FaceAssignmentState.UserRejected, limit, offset);
    }

    private sealed class DateColumn { public DateTime DateCreated { get; set; } }

    /// <summary>Every date a photo (with faces) was taken on, for building the year/month/day browser. Light: one DateTime per photo, not full rows.</summary>
    public async Task<List<DateTime>> GetFaceDatesAsync()
    {
        var c = await db.GetAsync();
        var rows = await c.QueryAsync<DateColumn>("SELECT DateCreated FROM Photos WHERE FaceCount > 0" + db.Scope("Id"));
        return rows.Select(r => r.DateCreated).ToList();
    }

    /// <summary>Every photo with faces, newest first — for the views that group client-side (continuous date scroll,
    /// folder view) rather than paging. Fine at the scales this app targets (see README); revisit if that changes.</summary>
    public async Task<List<PhotoEntity>> GetAllWithFacesAsync(PhotoTagFilter filter = PhotoTagFilter.All)
        => await GetPhotosWithFacesAsync(int.MaxValue, 0, filter);

    public async Task<List<PhotoEntity>> GetPhotosByDayAsync(DateTime day, int limit, int offset)
    {
        var c = await db.GetAsync();
        var start = day.Date; var end = start.AddDays(1);
        return await c.QueryAsync<PhotoEntity>(
            "SELECT * FROM Photos WHERE FaceCount > 0 AND DateCreated >= ? AND DateCreated < ? " + db.Scope("Id") + "ORDER BY DateCreated DESC LIMIT ? OFFSET ?",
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
        var list = ids.Distinct().ToList();
        var result = new List<FaceEntity>(list.Count);
        // chunked IN (...) lookups by primary key: never loads the whole Faces table
        for (var i = 0; i < list.Count; i += 400)
        {
            var chunk = list.Skip(i).Take(400).ToList();
            var marks = string.Join(",", chunk.Select(_ => "?"));
            result.AddRange(await c.QueryAsync<FaceEntity>($"SELECT * FROM Faces WHERE Id IN ({marks})", chunk.Cast<object>().ToArray()));
        }
        return result;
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

    public async Task<int> CountAsync() { var c = await db.GetAsync(); return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Faces" + db.Scope("PhotoId", "WHERE")); }

    public async Task<int> CountUnassignedAsync()
    {
        var c = await db.GetAsync();
        return await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Faces WHERE Id NOT IN (SELECT FaceId FROM PersonFaces WHERE State <> ?)" + db.Scope("PhotoId"), (int)FaceAssignmentState.UserRejected);
    }

    /// <summary>Faces that aren't part of any person yet (no look-alike found), best quality first.</summary>
    public async Task<List<FaceEntity>> GetUnassignedAsync(int limit = 300, int offset = 0)
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<FaceEntity>(
            "SELECT * FROM Faces WHERE Id NOT IN (SELECT FaceId FROM PersonFaces WHERE State <> ?)" + db.Scope("PhotoId") + "ORDER BY QualityScore DESC, Id LIMIT ? OFFSET ?",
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
    /// <summary>Everyone except people in the trash ("Recently removed"), unless <paramref name="includeDeleted"/>.</summary>
    public async Task<List<PersonEntity>> GetAllAsync(bool includeDeleted = false)
    {
        var c = await db.GetAsync();
        var all = await c.Table<PersonEntity>().ToListAsync();
        return includeDeleted ? all : all.Where(p => p.DeletedAt == null).ToList();
    }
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

    /// <summary>Every face link in one query (instead of one query per person).</summary>
    public async Task<List<PersonFaceEntity>> GetAllLinksAsync()
    {
        var c = await db.GetAsync();
        return await c.Table<PersonFaceEntity>().ToListAsync();
    }

    private sealed class StampRow { public int N { get; set; } public long S { get; set; } public string? M { get; set; } }

    /// <summary>A cheap fingerprint of "who is linked to what": changes whenever people, links, confirmations or rejections change.</summary>
    public async Task<string> GetChangeStampAsync()
    {
        var c = await db.GetAsync();
        var p = (await c.QueryAsync<StampRow>("SELECT COUNT(*) AS N, 0 AS S, MAX(UpdatedAt) AS M FROM Persons WHERE DeletedAt IS NULL")).First();
        var l = (await c.QueryAsync<StampRow>("SELECT COUNT(*) AS N, COALESCE(SUM(State * 3 + IsConfirmed), 0) AS S, NULL AS M FROM PersonFaces")).First();
        var ig = (await c.QueryAsync<StampRow>("SELECT COUNT(*) AS N, 0 AS S, NULL AS M FROM Persons WHERE IsIgnored = 1")).First();
        return $"{p.N}|{p.M}|{l.N}|{l.S}|{ig.N}";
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

    /// <summary>People with their counts. By default only the ones being tracked; pass <paramref name="ignored"/> = true for the "stopped tracking" list.
    /// Either way, people in the trash ("Recently removed") are left out — see <see cref="GetDeletedSummariesAsync"/>.</summary>
    public async Task<List<PersonSummary>> GetSummariesAsync(bool ignored = false)
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<PersonSummary>(
            "SELECT p.Id AS Id, p.DisplayName AS DisplayName, p.IsNamed AS IsNamed, p.RepresentativeFaceId AS RepresentativeFaceId, p.IsFavorite AS IsFavorite, " +
            "COUNT(DISTINCT f.PhotoId) AS PhotoCount, COUNT(f.Id) AS FaceCount " +
            "FROM Persons p LEFT JOIN PersonFaces pf ON pf.PersonId = p.Id AND pf.State <> ? " +
            "LEFT JOIN Faces f ON f.Id = pf.FaceId" + db.Scope("f.PhotoId", "AND") + "WHERE p.IsIgnored = ? AND p.DeletedAt IS NULL GROUP BY p.Id ORDER BY p.IsFavorite DESC, p.IsNamed DESC, PhotoCount DESC", (int)FaceAssignmentState.UserRejected, ignored ? 1 : 0);
    }

    /// <summary>The trash: people removed but not yet purged, most recently removed first.</summary>
    public async Task<List<PersonSummary>> GetDeletedSummariesAsync()
    {
        var c = await db.GetAsync();
        return await c.QueryAsync<PersonSummary>(
            "SELECT p.Id AS Id, p.DisplayName AS DisplayName, p.IsNamed AS IsNamed, p.RepresentativeFaceId AS RepresentativeFaceId, p.DeletedAt AS DeletedAt, " +
            "COUNT(DISTINCT f.PhotoId) AS PhotoCount, COUNT(f.Id) AS FaceCount " +
            "FROM Persons p LEFT JOIN PersonFaces pf ON pf.PersonId = p.Id AND pf.State <> ? " +
            "LEFT JOIN Faces f ON f.Id = pf.FaceId WHERE p.DeletedAt IS NOT NULL GROUP BY p.Id ORDER BY p.DeletedAt DESC", (int)FaceAssignmentState.UserRejected);
    }

    /// <summary>Permanently (and unrecoverably) removes anyone who has sat in the trash since before <paramref name="cutoff"/>. Returns how many.</summary>
    public async Task<int> PurgeDeletedOlderThanAsync(DateTime cutoff)
    {
        var c = await db.GetAsync();
        var stale = await c.Table<PersonEntity>().Where(p => p.DeletedAt != null && p.DeletedAt < cutoff).ToListAsync();
        foreach (var p in stale) await DeleteAsync(p.Id);
        return stale.Count;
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
    public bool IsFavorite { get; set; }
    /// <summary>Set only in <see cref="PersonRepository.GetDeletedSummariesAsync"/> — when this person was removed.</summary>
    public DateTime? DeletedAt { get; set; }
}

/// <summary>An audit trail of merges — view-only, see <see cref="MergeHistoryEntity"/>.</summary>
public sealed class MergeHistoryRepository(FaceDatabase db)
{
    public async Task AddAsync(MergeHistoryEntity entry) { var c = await db.GetAsync(); await c.InsertAsync(entry); }

    public async Task<List<MergeHistoryEntity>> GetRecentAsync(int limit = 100)
    {
        var c = await db.GetAsync();
        return await c.Table<MergeHistoryEntity>().OrderByDescending(e => e.MergedAt).Take(limit).ToListAsync();
    }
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
    public async Task<HashSet<string>> GetKeysWithPrefixAsync(string prefix)
    {
        var c = await db.GetAsync();
        var rows = await c.QueryAsync<SettingEntity>("SELECT * FROM Settings WHERE \"Key\" LIKE ?", prefix + "%");
        return rows.Select(r => r.Key).ToHashSet();
    }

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
