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
