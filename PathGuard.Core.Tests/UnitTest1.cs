using PathGuard.Core.Models;
using PathGuard.Core.Services;

namespace PathGuard.Core.Tests;

public class PathDiffEngineTests
{
    [Fact]
    public void ComputePathDiff_DetectsAddedRemovedAndMovedEntries()
    {
        var oldPath = @"C:\Tools;C:\Bin;C:\Old";
        var newPath = @"C:\Bin;C:\Tools;C:\New";

        var changes = PathDiffEngine.ComputePathDiff(oldPath, newPath);

        Assert.Contains(changes, c => c.Kind == PathEntryDiffKind.Added && c.NormalizedEntry == @"C:\New");
        Assert.Contains(changes, c => c.Kind == PathEntryDiffKind.Removed && c.NormalizedEntry == @"C:\Old");
        Assert.Contains(changes, c => c.Kind == PathEntryDiffKind.Moved && c.NormalizedEntry == @"C:\Tools");
    }

    [Fact]
    public void NormalizeEntry_RemovesQuotesAndTrailingSlash()
    {
        Assert.Equal(@"C:\Tools", PathDiffEngine.NormalizeEntry("\"C:\\Tools\\\""));
        Assert.Equal(@"C:\", PathDiffEngine.NormalizeEntry("C:\\"));
    }

    [Fact]
    public void SnapshotComparator_DetectsVariableChanges()
    {
        var oldSnapshot = CreateSnapshot(1, "OLD", "C:\\Old");
        var newSnapshot = CreateSnapshot(2, "NEW", "C:\\New");

        var diff = SnapshotComparator.Compare(oldSnapshot, newSnapshot);

        Assert.Single(diff.VariableChanges);
        Assert.Equal(VariableChangeKind.Modified, diff.VariableChanges[0].Kind);
    }

    private static EnvironmentSnapshot CreateSnapshot(long id, string javaHome, string path)
    {
        return new EnvironmentSnapshot(
            id,
            DateTimeOffset.UtcNow,
            EnvironmentScope.User,
            "Test",
            "hash",
            new[]
            {
                new EnvironmentVariableEntry("JAVA_HOME", javaHome, RegistryValueKindType.String),
                new EnvironmentVariableEntry("PATH", path, RegistryValueKindType.ExpandString)
            });
    }
}

public class SensitiveVariablePolicyTests
{
    [Theory]
    [InlineData("API_TOKEN")]
    [InlineData("CLIENT_SECRET")]
    [InlineData("NVIDIA_API_KEY")]
    [InlineData("USER_PASSWORD")]
    [InlineData("PASSWORD_HINT")]
    public void IsSensitive_RecognizesCredentialVariableNames(string name)
    {
        Assert.True(SensitiveVariablePolicy.IsSensitive(name));
    }

    [Theory]
    [InlineData("PATH")]
    [InlineData("JAVA_HOME")]
    [InlineData("MONKEY")]
    public void IsSensitive_DoesNotMarkOrdinaryNames(string name)
    {
        Assert.False(SensitiveVariablePolicy.IsSensitive(name));
    }

    [Fact]
    public void MaskValue_HidesSecretsUnlessExplicitlyRevealed()
    {
        Assert.Equal("[oculto]", SensitiveVariablePolicy.MaskValue("API_TOKEN", "secret-value", revealSensitiveValues: false));
        Assert.Equal("secret-value", SensitiveVariablePolicy.MaskValue("API_TOKEN", "secret-value", revealSensitiveValues: true));
        Assert.Equal("C:\\Tools", SensitiveVariablePolicy.MaskValue("PATH", "C:\\Tools", revealSensitiveValues: false));
        Assert.Equal("[oculto]", SensitiveVariablePolicy.MaskValue("DATABASE_URL", "postgres://user:password123@db.example/app", revealSensitiveValues: false));
        Assert.Equal("[oculto]", SensitiveVariablePolicy.MaskValue("DB_CONNECTION", "Server=db;Uid=app;Pwd=password123;", revealSensitiveValues: false));
    }
}
