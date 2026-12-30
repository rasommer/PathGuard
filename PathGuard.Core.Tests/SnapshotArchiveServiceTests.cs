using System.Security.Cryptography;
using System.Text;
using PathGuard.Core.Models;
using PathGuard.Core.Storage;

namespace PathGuard.Core.Tests;

public sealed class SnapshotArchiveServiceTests
{
    [Fact]
    public async Task ExportAndImport_RoundTripsSnapshotsWithoutWritingPlaintextToArchive()
    {
        var path = Path.Combine(Path.GetTempPath(), $"PathGuard-{Guid.NewGuid():N}.pgbackup");
        var snapshot = new EnvironmentSnapshot(
            42,
            DateTimeOffset.UtcNow,
            EnvironmentScope.User,
            "Test",
            "snapshot-content-hash",
            new[]
            {
                new EnvironmentVariableEntry("DATABASE_URL", "postgres://user:database-password@localhost/app", RegistryValueKindType.String),
                new EnvironmentVariableEntry("PATH", "C:\\Tools", RegistryValueKindType.ExpandString)
            },
            "backup test");

        try
        {
            var service = new SnapshotArchiveService();
            await service.ExportAsync(path, new[] { snapshot }, "long-test-password-2026");

            var archiveText = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("database-password", archiveText, StringComparison.Ordinal);
            Assert.DoesNotContain("postgres://user", archiveText, StringComparison.Ordinal);

            var imported = await service.ImportAsync(path, "long-test-password-2026");
            var restored = Assert.Single(imported);
            Assert.Equal(snapshot.Id, restored.Id);
            Assert.Equal(snapshot.ContentHash, restored.ContentHash);
            Assert.Equal(snapshot.Variables, restored.Variables);
            Assert.Equal(snapshot.Variables[1].ValueKind, restored.Variables[1].ValueKind);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task Import_RejectsIncorrectPassword()
    {
        var path = Path.Combine(Path.GetTempPath(), $"PathGuard-{Guid.NewGuid():N}.pgbackup");
        try
        {
            var service = new SnapshotArchiveService();
            await service.ExportAsync(path, Array.Empty<EnvironmentSnapshot>(), "long-test-password-2026");

            await Assert.ThrowsAnyAsync<CryptographicException>(() => service.ImportAsync(path, "another-test-password"));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task Export_RequiresStrongPassword()
    {
        var path = Path.Combine(Path.GetTempPath(), $"PathGuard-{Guid.NewGuid():N}.pgbackup");
        var service = new SnapshotArchiveService();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ExportAsync(path, Array.Empty<EnvironmentSnapshot>(), "short"));

        Assert.False(File.Exists(path));
    }
}
