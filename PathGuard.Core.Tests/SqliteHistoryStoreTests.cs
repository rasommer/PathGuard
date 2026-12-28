using System.Text;
using Microsoft.Data.Sqlite;
using PathGuard.Core.Models;
using PathGuard.Core.Storage;

namespace PathGuard.Core.Tests;

public sealed class SqliteHistoryStoreTests
{
    [Fact]
    public async Task ProtectsStoredValuesAndMigratesLegacyPlaintext()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PathGuardTests", Guid.NewGuid().ToString("N"));
        var databasePath = Path.Combine(directory, "history.db");
        var protector = new TestValueProtector();

        try
        {
            var store = new SqliteHistoryStore(protector, databasePath);
            await store.InitializeAsync();
            var snapshot = new EnvironmentSnapshot(
                0,
                DateTimeOffset.UtcNow,
                EnvironmentScope.User,
                "Test",
                "snapshot-hash-secret",
                new[]
                {
                    new EnvironmentVariableEntry("API_TOKEN", "credential-value-secret", RegistryValueKindType.String)
                });

            var saved = await store.SaveIfChangedAsync(snapshot);
            Assert.NotNull(saved);

            var stored = await ReadStoredValuesAsync(databasePath);
            Assert.StartsWith("TESTPROTECTED:", stored.RawValue, StringComparison.Ordinal);
            Assert.StartsWith("TESTPROTECTED:", stored.ContentHash, StringComparison.Ordinal);
            Assert.DoesNotContain("credential-value-secret", stored.RawValue, StringComparison.Ordinal);
            Assert.DoesNotContain("snapshot-hash-secret", stored.ContentHash, StringComparison.Ordinal);

            await SetLegacyPlaintextAsync(databasePath, "credential-value-secret", "snapshot-hash-secret");
            await store.InitializeAsync();

            stored = await ReadStoredValuesAsync(databasePath);
            Assert.StartsWith("TESTPROTECTED:", stored.RawValue, StringComparison.Ordinal);
            Assert.StartsWith("TESTPROTECTED:", stored.ContentHash, StringComparison.Ordinal);

            var loaded = await store.GetLatestSnapshotAsync(EnvironmentScope.User);
            Assert.NotNull(loaded);
            Assert.Equal("snapshot-hash-secret", loaded.ContentHash);
            Assert.Equal("credential-value-secret", Assert.Single(loaded.Variables).RawValue);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static async Task<(string RawValue, string ContentHash)> ReadStoredValuesAsync(string databasePath)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT (SELECT RawValue FROM SnapshotVariables LIMIT 1), (SELECT ContentHash FROM Snapshots LIMIT 1);";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetString(1));
    }

    private static async Task SetLegacyPlaintextAsync(string databasePath, string rawValue, string contentHash)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM StoreMetadata WHERE Key = 'value-protection';
            UPDATE SnapshotVariables SET RawValue = $rawValue;
            UPDATE Snapshots SET ContentHash = $contentHash;
            """;
        command.Parameters.AddWithValue("$rawValue", rawValue);
        command.Parameters.AddWithValue("$contentHash", contentHash);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class TestValueProtector : IValueProtector
    {
        private const string Prefix = "TESTPROTECTED:";

        public bool IsProtected(string value) => value.StartsWith(Prefix, StringComparison.Ordinal);

        public string Protect(string value) => Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

        public string Unprotect(string protectedValue)
        {
            if (!IsProtected(protectedValue))
            {
                throw new ArgumentException("Value is not protected.", nameof(protectedValue));
            }

            return Encoding.UTF8.GetString(Convert.FromBase64String(protectedValue[Prefix.Length..]));
        }
    }
}
