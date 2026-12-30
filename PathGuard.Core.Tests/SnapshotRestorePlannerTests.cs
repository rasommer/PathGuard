using PathGuard.Core.Models;
using PathGuard.Core.Services;

namespace PathGuard.Core.Tests;

public sealed class SnapshotRestorePlannerTests
{
    [Fact]
    public void Create_IncludesCurrentOnlyVariablesAsRemovableItems()
    {
        var snapshot = new[]
        {
            Entry("PATH", "C:\\Tools"),
            Entry("KEPT", "old")
        };
        var current = new[]
        {
            Entry("PATH", "C:\\Tools;C:\\New"),
            Entry("KEPT", "current"),
            Entry("NEW_VARIABLE", "remove-me")
        };

        var items = SnapshotRestorePlanner.Create(snapshot, current);

        var removal = Assert.Single(items.Where(item => item.Name == "NEW_VARIABLE"));
        Assert.Null(removal.SnapshotEntry);
        Assert.Equal("remove-me", removal.CurrentEntry?.RawValue);
        Assert.False(removal.ExistsInSnapshot);
        Assert.True(removal.ExistsCurrently);
        Assert.Equal(SnapshotVariableStatus.AddedAfterSnapshot, removal.Status);
        Assert.True(removal.CanApply);
    }

    [Fact]
    public void Create_MatchesVariableNamesWithoutCaseSensitivity()
    {
        var items = SnapshotRestorePlanner.Create(
            new[] { Entry("PathGuard_TEST", "old") },
            new[] { Entry("pathguard_test", "current") });

        var item = Assert.Single(items);
        Assert.Equal("PathGuard_TEST", item.Name);
        Assert.Equal("old", item.SnapshotEntry?.RawValue);
        Assert.Equal("current", item.CurrentEntry?.RawValue);
        Assert.Equal(SnapshotVariableStatus.Modified, item.Status);
    }

    [Fact]
    public void Create_KeepsSnapshotVariablesThatWereRemovedFromCurrentEnvironmentRestorable()
    {
        var items = SnapshotRestorePlanner.Create(
            new[] { Entry("REMOVED_LATER", "snapshot-value") },
            Array.Empty<EnvironmentVariableEntry>());

        var item = Assert.Single(items);
        Assert.Equal("snapshot-value", item.SnapshotEntry?.RawValue);
        Assert.Null(item.CurrentEntry);
        Assert.True(item.ExistsInSnapshot);
        Assert.False(item.ExistsCurrently);
        Assert.Equal(SnapshotVariableStatus.RemovedAfterSnapshot, item.Status);
        Assert.True(item.CanApply);
    }

    [Fact]
    public void Create_MarksEqualVariablesAsUnchangedAndNotActionable()
    {
        var items = SnapshotRestorePlanner.Create(
            new[] { Entry("SAME", "value") },
            new[] { Entry("SAME", "value") });

        var item = Assert.Single(items);
        Assert.Equal(SnapshotVariableStatus.Unchanged, item.Status);
        Assert.False(item.CanApply);
    }

    private static EnvironmentVariableEntry Entry(string name, string value) =>
        new(name, value, RegistryValueKindType.String);
}
