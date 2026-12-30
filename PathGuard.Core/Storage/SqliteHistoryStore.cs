using Microsoft.Data.Sqlite;
using PathGuard.Core.Models;
using PathGuard.Core.Services;

namespace PathGuard.Core.Storage;

public sealed class SqliteHistoryStore
{
    private const string ValueProtectionMetadataKey = "value-protection";
    private const string ValueProtectionVersion = "v1";
    private readonly string _connectionString;
    private readonly IValueProtector _valueProtector;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public string DatabasePath { get; }

    public SqliteHistoryStore(IValueProtector valueProtector, string? databasePath = null)
    {
        _valueProtector = valueProtector ?? throw new ArgumentNullException(nameof(valueProtector));
        DatabasePath = databasePath ?? GetDefaultDatabasePath();
        var dir = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }

    public static string GetDefaultDatabasePath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(appData, "PathGuard", "history.db");
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct = default)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);

        using var pragma = conn.CreateCommand();
        pragma.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = FULL;
            PRAGMA busy_timeout = 5000;
            PRAGMA foreign_keys = ON;
            PRAGMA secure_delete = ON;
            """;
        await pragma.ExecuteNonQueryAsync(ct);

        return conn;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS Snapshots (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    CapturedAtUtc TEXT NOT NULL,
                    Scope INTEGER NOT NULL,
                    Trigger TEXT NOT NULL,
                    ContentHash TEXT NOT NULL,
                    Summary TEXT NOT NULL
                );

                CREATE INDEX IF NOT EXISTS IX_Snapshots_Scope_Id
                    ON Snapshots (Scope, Id DESC);

                CREATE TABLE IF NOT EXISTS SnapshotVariables (
                    SnapshotId INTEGER NOT NULL,
                    Name TEXT NOT NULL,
                    RawValue TEXT NOT NULL,
                    ValueKind INTEGER NOT NULL,
                    PRIMARY KEY (SnapshotId, Name),
                    FOREIGN KEY (SnapshotId) REFERENCES Snapshots(Id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS StoreMetadata (
                    Key TEXT PRIMARY KEY,
                    Value TEXT NOT NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct);
            await ProtectLegacyDataAsync(conn, ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ProtectLegacyDataAsync(SqliteConnection conn, CancellationToken ct)
    {
        using (var metadata = conn.CreateCommand())
        {
            metadata.CommandText = "SELECT Value FROM StoreMetadata WHERE Key = $key;";
            metadata.Parameters.AddWithValue("$key", ValueProtectionMetadataKey);
            var version = await metadata.ExecuteScalarAsync(ct);
            if (string.Equals(version as string, ValueProtectionVersion, StringComparison.Ordinal))
            {
                return;
            }
        }

        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        var legacyHashes = new List<(long Id, string Value)>();
        using (var query = conn.CreateCommand())
        {
            query.Transaction = tx;
            query.CommandText = "SELECT Id, ContentHash FROM Snapshots;";
            await using var reader = await query.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var value = reader.GetString(1);
                if (!_valueProtector.IsProtected(value))
                {
                    legacyHashes.Add((reader.GetInt64(0), value));
                }
            }
        }

        foreach (var (id, value) in legacyHashes)
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = "UPDATE Snapshots SET ContentHash = $protected WHERE Id = $id AND ContentHash = $plain;";
            update.Parameters.AddWithValue("$protected", _valueProtector.Protect(value));
            update.Parameters.AddWithValue("$id", id);
            update.Parameters.AddWithValue("$plain", value);
            await update.ExecuteNonQueryAsync(ct);
        }

        var legacyVariables = new List<(long SnapshotId, string Name, string Value)>();
        using (var query = conn.CreateCommand())
        {
            query.Transaction = tx;
            query.CommandText = "SELECT SnapshotId, Name, RawValue FROM SnapshotVariables;";
            await using var reader = await query.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var value = reader.GetString(2);
                if (!_valueProtector.IsProtected(value))
                {
                    legacyVariables.Add((reader.GetInt64(0), reader.GetString(1), value));
                }
            }
        }

        foreach (var (snapshotId, name, value) in legacyVariables)
        {
            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText = "UPDATE SnapshotVariables SET RawValue = $protected WHERE SnapshotId = $snapshotId AND Name = $name AND RawValue = $plain;";
            update.Parameters.AddWithValue("$protected", _valueProtector.Protect(value));
            update.Parameters.AddWithValue("$snapshotId", snapshotId);
            update.Parameters.AddWithValue("$name", name);
            update.Parameters.AddWithValue("$plain", value);
            await update.ExecuteNonQueryAsync(ct);
        }

        using (var metadata = conn.CreateCommand())
        {
            metadata.Transaction = tx;
            metadata.CommandText = "INSERT INTO StoreMetadata (Key, Value) VALUES ($key, $value) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;";
            metadata.Parameters.AddWithValue("$key", ValueProtectionMetadataKey);
            metadata.Parameters.AddWithValue("$value", ValueProtectionVersion);
            await metadata.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    private string UnprotectStoredValue(string value) =>
        _valueProtector.IsProtected(value) ? _valueProtector.Unprotect(value) : value;

    public Task<EnvironmentSnapshot?> SaveIfChangedAsync(
        EnvironmentSnapshot snapshot,
        CancellationToken ct = default) =>
        SaveSnapshotCoreAsync(snapshot, forceSave: false, ct);

    public async Task<EnvironmentSnapshot> SaveSnapshotAsync(
        EnvironmentSnapshot snapshot,
        CancellationToken ct = default)
    {
        var saved = await SaveSnapshotCoreAsync(snapshot, forceSave: true, ct);
        return saved ?? throw new InvalidOperationException("The requested snapshot was not saved.");
    }

    private async Task<EnvironmentSnapshot?> SaveSnapshotCoreAsync(
        EnvironmentSnapshot snapshot,
        bool forceSave,
        CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await using var conn = await OpenConnectionAsync(ct);
            var latest = await GetLatestInternalAsync(conn, snapshot.Scope, ct);
            if (!forceSave && latest is not null &&
                string.Equals(latest.ContentHash, snapshot.ContentHash, StringComparison.Ordinal))
            {
                return null;
            }

            var summary = string.IsNullOrWhiteSpace(snapshot.Summary)
                ? SnapshotComparator.BuildSummary(latest, snapshot)
                : snapshot.Summary;

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

            long newId;
            using (var insertSnap = conn.CreateCommand())
            {
                insertSnap.Transaction = tx;
                insertSnap.CommandText = """
                    INSERT INTO Snapshots (CapturedAtUtc, Scope, Trigger, ContentHash, Summary)
                    VALUES ($capturedAt, $scope, $trigger, $hash, $summary);
                    SELECT last_insert_rowid();
                    """;
                insertSnap.Parameters.AddWithValue("$capturedAt", snapshot.CapturedAtUtc.UtcDateTime.ToString("O"));
                insertSnap.Parameters.AddWithValue("$scope", (int)snapshot.Scope);
                insertSnap.Parameters.AddWithValue("$trigger", snapshot.Trigger);
                insertSnap.Parameters.AddWithValue("$hash", _valueProtector.Protect(snapshot.ContentHash));
                insertSnap.Parameters.AddWithValue("$summary", summary);

                newId = (long)(await insertSnap.ExecuteScalarAsync(ct))!;
            }

            foreach (var v in snapshot.Variables)
            {
                using var insertVar = conn.CreateCommand();
                insertVar.Transaction = tx;
                insertVar.CommandText = """
                    INSERT INTO SnapshotVariables (SnapshotId, Name, RawValue, ValueKind)
                    VALUES ($snapshotId, $name, $rawValue, $valueKind);
                    """;
                insertVar.Parameters.AddWithValue("$snapshotId", newId);
                insertVar.Parameters.AddWithValue("$name", v.Name);
                insertVar.Parameters.AddWithValue("$rawValue", _valueProtector.Protect(v.RawValue));
                insertVar.Parameters.AddWithValue("$valueKind", (int)v.ValueKind);
                await insertVar.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);

            return snapshot with { Id = newId, Summary = summary };
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<IReadOnlyList<EnvironmentSnapshot>> GetSnapshotsAsync(
        EnvironmentScope? scope = null,
        int limit = 200,
        CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = scope is null
            ? """
              SELECT Id, CapturedAtUtc, Scope, Trigger, ContentHash, Summary
              FROM Snapshots
              ORDER BY Id DESC
              LIMIT $limit;
              """
            : """
              SELECT Id, CapturedAtUtc, Scope, Trigger, ContentHash, Summary
              FROM Snapshots
              WHERE Scope = $scope
              ORDER BY Id DESC
              LIMIT $limit;
              """;

        if (scope is not null)
        {
            cmd.Parameters.AddWithValue("$scope", (int)scope.Value);
        }
        cmd.Parameters.AddWithValue("$limit", limit);

        var headers = new List<(long Id, DateTimeOffset CapturedAt, EnvironmentScope Scope, string Trigger, string Hash, string Summary)>();
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                headers.Add((
                    reader.GetInt64(0),
                    DateTimeOffset.Parse(reader.GetString(1)),
                    (EnvironmentScope)reader.GetInt32(2),
                    reader.GetString(3),
                    UnprotectStoredValue(reader.GetString(4)),
                    reader.GetString(5)));
            }
        }

        var result = new List<EnvironmentSnapshot>(headers.Count);
        foreach (var h in headers)
        {
            var vars = await GetVariablesForSnapshotAsync(conn, h.Id, ct);
            result.Add(new EnvironmentSnapshot(h.Id, h.CapturedAt, h.Scope, h.Trigger, h.Hash, vars, h.Summary));
        }

        return result;
    }

    public async Task<EnvironmentSnapshot?> GetLatestSnapshotAsync(EnvironmentScope scope, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        return await GetLatestInternalAsync(conn, scope, ct);
    }

    public async Task<EnvironmentSnapshot?> GetPreviousSnapshotAsync(EnvironmentScope scope, long beforeId, CancellationToken ct = default)
    {
        await using var conn = await OpenConnectionAsync(ct);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, CapturedAtUtc, Scope, Trigger, ContentHash, Summary
            FROM Snapshots
            WHERE Scope = $scope AND Id < $beforeId
            ORDER BY Id DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$scope", (int)scope);
        cmd.Parameters.AddWithValue("$beforeId", beforeId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        var id = reader.GetInt64(0);
        var capturedAt = DateTimeOffset.Parse(reader.GetString(1));
        var trigger = reader.GetString(3);
        var hash = UnprotectStoredValue(reader.GetString(4));
        var summary = reader.GetString(5);
        await reader.CloseAsync();

        var vars = await GetVariablesForSnapshotAsync(conn, id, ct);
        return new EnvironmentSnapshot(id, capturedAt, scope, trigger, hash, vars, summary);
    }

    private async Task<EnvironmentSnapshot?> GetLatestInternalAsync(
        SqliteConnection conn,
        EnvironmentScope scope,
        CancellationToken ct)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, CapturedAtUtc, Scope, Trigger, ContentHash, Summary
            FROM Snapshots
            WHERE Scope = $scope
            ORDER BY Id DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$scope", (int)scope);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        var id = reader.GetInt64(0);
        var capturedAt = DateTimeOffset.Parse(reader.GetString(1));
        var trigger = reader.GetString(3);
        var hash = UnprotectStoredValue(reader.GetString(4));
        var summary = reader.GetString(5);
        await reader.CloseAsync();

        var vars = await GetVariablesForSnapshotAsync(conn, id, ct);
        return new EnvironmentSnapshot(id, capturedAt, scope, trigger, hash, vars, summary);
    }

    private async Task<IReadOnlyList<EnvironmentVariableEntry>> GetVariablesForSnapshotAsync(
        SqliteConnection conn,
        long snapshotId,
        CancellationToken ct)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Name, RawValue, ValueKind
            FROM SnapshotVariables
            WHERE SnapshotId = $snapshotId
            ORDER BY Name COLLATE NOCASE;
            """;
        cmd.Parameters.AddWithValue("$snapshotId", snapshotId);

        var list = new List<EnvironmentVariableEntry>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new EnvironmentVariableEntry(
                reader.GetString(0),
                UnprotectStoredValue(reader.GetString(1)),
                (RegistryValueKindType)reader.GetInt32(2)));
        }
        return list;
    }
}
