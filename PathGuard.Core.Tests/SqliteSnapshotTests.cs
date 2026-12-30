using System.Text;
using Microsoft.Data.Sqlite;
using PathGuard.Core.Models;
using PathGuard.Core.Storage;

namespace PathGuard.Core.Tests;

public sealed class SqliteSnapshotTests
{
    [Fact]
    public async Task SaveSnapshotAsync_AlwaysCreatesRecoverySnapshotWhenContentIsUnchanged()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PathGuardTests", Guid.NewGuid().ToString("N"));
        var databasePath = Path.Combine(directory, "history.db");
        SqliteConnection.ClearAllPools();

        try
        {
            var store = new SqliteHistoryStore(new TestValueProtector(), databasePath);
            await store.InitializeAsync();
            var snapshot = new EnvironmentSnapshot(
                0,
                DateTimeOffset.UtcNow,
                EnvironmentScope.User,
                "BeforeRestore",
                "same-content-hash",
                new[] { new EnvironmentVariableEntry("PATH", "C:\\Tools", RegistryValueKindType.ExpandString) });

            var first = await store.SaveSnapshotAsync(snapshot);
            var second = await store.SaveSnapshotAsync(snapshot);

            Assert.NotEqual(first.Id, second.Id);
            var snapshots = await store.GetSnapshotsAsync(EnvironmentScope.User);
            Assert.Equal(2, snapshots.Count);
            Assert.All(snapshots, saved => Assert.Equal("same-content-hash", saved.ContentHash));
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

    private sealed class TestValueProtector : IValueProtector
    {
        private const string Prefix = "TESTPROTECTED:";

        public bool IsProtected(string value) => value.StartsWith(Prefix, StringComparison.Ordinal);

        public string Protect(string value) => Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

        public string Unprotect(string protectedValue) =>
            Encoding.UTF8.GetString(Convert.FromBase64String(protectedValue[Prefix.Length..]));
    }
}
