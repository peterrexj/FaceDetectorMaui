using FaceVault.Core.Data.Entities;
using SQLite;

namespace FaceVault.Core.Data;

/// <summary>SQLite connection with explicit, versioned migrations (plan §72).</summary>
public sealed class FaceDatabase
{
    public const int CurrentSchemaVersion = 3;
    private readonly string _path;
    private readonly SemaphoreSlim _init = new(1, 1);
    private SQLiteAsyncConnection? _conn;

    public FaceDatabase(string path) => _path = path;
    public string Path => _path;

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
}
