using FaceVault.Core.Data.Entities;
using SQLite;

namespace FaceVault.Core.Data;

/// <summary>SQLite connection with explicit, versioned migrations (plan §72).</summary>
public sealed class FaceDatabase
{
    public const int CurrentSchemaVersion = 5;
    private readonly string _path;
    private readonly SemaphoreSlim _init = new(1, 1);
    private SQLiteAsyncConnection? _conn;

    public FaceDatabase(string path) => _path = path;
    public string Path => _path;

    /// <summary>Free version: only the first N scanned photos (in the order they were added) are visible to lists and counts.
    /// Null = no limit. Set by FreeTierService; nothing is deleted, unlocking brings the rest straight back.</summary>
    public int? PhotoCap { get; set; }

    /// <summary>SQL that keeps <paramref name="column"/> to the photos the free version shows ("" when there is no cap).</summary>
    public string Scope(string column, string joiner = "AND")
        => PhotoCap is { } n ? $" {joiner} {column} IN (SELECT Id FROM Photos WHERE ScanStatus IN (1, 3) ORDER BY rowid LIMIT {n}) " : " ";

    public async Task<SQLiteAsyncConnection> GetAsync()
    {
        if (_conn != null) return _conn;
        await _init.WaitAsync();
        try
        {
            if (_conn != null) return _conn;
            var conn = new SQLiteAsyncConnection(_path,
                SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.SharedCache);
            await conn.EnableWriteAheadLoggingAsync();
            await MigrateAsync(conn);
            _conn = conn;
            return conn;
        }
        finally { _init.Release(); }
    }

    private static async Task MigrateAsync(SQLiteAsyncConnection c)
    {
        await c.CreateTableAsync<SettingEntity>();
        var row = await c.FindAsync<SettingEntity>(SettingKeys.SchemaVersion);
        var version = row == null ? 0 : int.Parse(row.Value ?? "0");

        if (version < 1)
        {
            await c.CreateTableAsync<PhotoEntity>();
            await c.CreateTableAsync<FaceEntity>();
            await c.CreateTableAsync<PersonEntity>();
            await c.CreateTableAsync<PersonFaceEntity>();
            await c.CreateTableAsync<ScanJobEntity>();
        }
        if (version is >= 1 and < 3) await c.CreateTableAsync<PersonEntity>();   // adds PrimaryFaceId (v2) and IsIgnored (v3)
        if (version is >= 1 and < 4) await c.CreateTableAsync<PersonEntity>();   // adds DeletedAt (v4)
        if (version is >= 1 and < 5) await c.CreateTableAsync<PersonEntity>();   // adds IsFavorite (v5)
        if (version < 4) await c.CreateTableAsync<MergeHistoryEntity>();

        await c.InsertOrReplaceAsync(new SettingEntity { Key = SettingKeys.SchemaVersion, Value = CurrentSchemaVersion.ToString() });
    }

    /// <summary>Deletes all recognition data (embeddings, people, scan metadata) but never original photos.</summary>
    public async Task ResetAsync()
    {
        var c = await GetAsync();
        await c.RunInTransactionAsync(t =>
        {
            t.Execute("DELETE FROM PersonFaces");
            t.Execute("DELETE FROM Persons");
            t.Execute("DELETE FROM Faces");
            t.Execute("DELETE FROM Photos");
            t.Execute("DELETE FROM ScanJobs");
            t.Execute("DELETE FROM MergeHistory");
        });
        await c.ExecuteAsync("VACUUM");
    }
}

public static class SettingKeys
{
    public const string SchemaVersion = "SchemaVersion";
    public const string EmbeddingModelVersion = "EmbeddingModelVersion";
    public const string ScanMode = "ScanMode";
    public const string StrongThreshold = "StrongMatchThreshold";
    public const string PossibleThreshold = "PossibleMatchThreshold";
    public const string ClusterThreshold = "ClusterThreshold";
    public const string OnboardingDone = "OnboardingDone";
    /// <summary>Comma-separated folder ids to scan; missing/empty = the whole library.</summary>
    public const string ScanFolders = "ScanFolders";
    /// <summary>"Continuous" (default) or "DrillDown" — how the Photos "Date" browse mode is displayed.</summary>
    public const string DateBrowseMode = "DateBrowseMode";
    /// <summary>"Day" (default) or "Month" — header granularity for the continuous date view.</summary>
    public const string DateGranularity = "DateGranularity";
    /// <summary>Comma-separated folder ids hidden from the Photos "Folder" browse view (display filter only — never affects scanning).</summary>
    public const string HiddenFolders = "HiddenFolders";
}
