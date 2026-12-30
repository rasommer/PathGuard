namespace PathGuard.Core.Models;

public enum EnvironmentScope
{
    User = 0,
    Machine = 1
}

public enum RegistryValueKindType
{
    String = 0,       // REG_SZ
    ExpandString = 1, // REG_EXPAND_SZ
    Unknown = 2
}

public sealed record EnvironmentVariableEntry(
    string Name,
    string RawValue,
    RegistryValueKindType ValueKind);

public sealed record EnvironmentSnapshot(
    long Id,
    DateTimeOffset CapturedAtUtc,
    EnvironmentScope Scope,
    string Trigger,
    string ContentHash,
    IReadOnlyList<EnvironmentVariableEntry> Variables,
    string Summary = "")
{
    public string ScopeDisplayName => Scope == EnvironmentScope.User ? "Usuário" : "Máquina";

    public EnvironmentVariableEntry? GetPathEntry() =>
        Variables.FirstOrDefault(v => string.Equals(v.Name, "PATH", StringComparison.OrdinalIgnoreCase));

    public string GetPathRaw() => GetPathEntry()?.RawValue ?? string.Empty;
}

public enum PathEntryDiffKind
{
    Unchanged = 0,
    Added = 1,
    Removed = 2,
    Moved = 3
}

public sealed record PathEntryChange(
    string RawEntry,
    string NormalizedEntry,
    PathEntryDiffKind Kind,
    int? OldIndex,
    int? NewIndex);

public enum VariableChangeKind
{
    Added = 0,
    Removed = 1,
    Modified = 2
}

public sealed record VariableChange(
    string Name,
    VariableChangeKind Kind,
    string? OldValue,
    string? NewValue,
    RegistryValueKindType? OldKind,
    RegistryValueKindType? NewKind);

public sealed record SnapshotDiff(
    long? FromSnapshotId,
    long ToSnapshotId,
    EnvironmentScope Scope,
    IReadOnlyList<PathEntryChange> PathChanges,
    IReadOnlyList<VariableChange> VariableChanges)
{
    public bool HasChanges =>
        PathChanges.Any(p => p.Kind != PathEntryDiffKind.Unchanged) ||
        VariableChanges.Count > 0;
}

public sealed record PathDiagnostic(
    string Entry,
    string Severity,
    string Message);
