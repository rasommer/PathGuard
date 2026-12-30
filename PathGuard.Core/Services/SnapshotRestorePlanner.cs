using PathGuard.Core.Models;

namespace PathGuard.Core.Services;

public enum SnapshotVariableStatus
{
    Unchanged,
    Modified,
    AddedAfterSnapshot,
    RemovedAfterSnapshot
}

public sealed record SnapshotRestoreItem(
    EnvironmentVariableEntry? SnapshotEntry,
    EnvironmentVariableEntry? CurrentEntry)
{
    public string Name => SnapshotEntry?.Name ?? CurrentEntry!.Name;
    public bool ExistsInSnapshot => SnapshotEntry is not null;
    public bool ExistsCurrently => CurrentEntry is not null;

    public SnapshotVariableStatus Status => (SnapshotEntry, CurrentEntry) switch
    {
        (null, not null) => SnapshotVariableStatus.AddedAfterSnapshot,
        (not null, null) => SnapshotVariableStatus.RemovedAfterSnapshot,
        (not null, not null) when SnapshotEntry.ValueKind == CurrentEntry.ValueKind &&
                                    string.Equals(SnapshotEntry.RawValue, CurrentEntry.RawValue, StringComparison.Ordinal) =>
            SnapshotVariableStatus.Unchanged,
        (not null, not null) => SnapshotVariableStatus.Modified,
        _ => throw new InvalidOperationException("A restore item must exist in either the snapshot or current environment.")
    };

    public bool CanApply => Status != SnapshotVariableStatus.Unchanged;
}

public static class SnapshotRestorePlanner
{
    public static IReadOnlyList<SnapshotRestoreItem> Create(
        IEnumerable<EnvironmentVariableEntry> snapshotVariables,
        IEnumerable<EnvironmentVariableEntry> currentVariables)
    {
        ArgumentNullException.ThrowIfNull(snapshotVariables);
        ArgumentNullException.ThrowIfNull(currentVariables);

        var currentByName = currentVariables.ToDictionary(v => v.Name, StringComparer.OrdinalIgnoreCase);
        var items = new List<SnapshotRestoreItem>();

        foreach (var snapshotVariable in snapshotVariables)
        {
            currentByName.Remove(snapshotVariable.Name, out var currentVariable);
            items.Add(new SnapshotRestoreItem(snapshotVariable, currentVariable));
        }

        items.AddRange(currentByName.Values
            .OrderBy(variable => variable.Name, StringComparer.OrdinalIgnoreCase)
            .Select(variable => new SnapshotRestoreItem(null, variable)));

        return items;
    }
}
