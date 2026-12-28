using System.Security.Cryptography;
using System.Text;
using PathGuard.Core.Models;

namespace PathGuard.Core.Services;

public static class SnapshotComparator
{
    public static string ComputeContentHash(EnvironmentScope scope, IEnumerable<EnvironmentVariableEntry> variables)
    {
        var ordered = variables
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sb = new StringBuilder();
        sb.Append((int)scope).Append('\n');
        foreach (var v in ordered)
        {
            sb.Append(v.Name.ToUpperInvariant())
              .Append('=')
              .Append((int)v.ValueKind)
              .Append(':')
              .Append(v.RawValue)
              .Append('\n');
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes);
    }

    public static SnapshotDiff Compare(EnvironmentSnapshot? previous, EnvironmentSnapshot current)
    {
        var oldPath = previous?.GetPathRaw();
        var newPath = current.GetPathRaw();
        var pathChanges = PathDiffEngine.ComputePathDiff(oldPath, newPath);

        var oldVars = (previous?.Variables ?? Array.Empty<EnvironmentVariableEntry>())
            .Where(v => !string.Equals(v.Name, "PATH", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(v => v.Name, StringComparer.OrdinalIgnoreCase);

        var newVars = current.Variables
            .Where(v => !string.Equals(v.Name, "PATH", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(v => v.Name, StringComparer.OrdinalIgnoreCase);

        var varChanges = new List<VariableChange>();

        foreach (var (name, newEntry) in newVars.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!oldVars.TryGetValue(name, out var oldEntry))
            {
                varChanges.Add(new VariableChange(
                    newEntry.Name,
                    VariableChangeKind.Added,
                    OldValue: null,
                    NewValue: newEntry.RawValue,
                    OldKind: null,
                    NewKind: newEntry.ValueKind));
            }
            else if (!string.Equals(oldEntry.RawValue, newEntry.RawValue, StringComparison.Ordinal) ||
                     oldEntry.ValueKind != newEntry.ValueKind)
            {
                varChanges.Add(new VariableChange(
                    newEntry.Name,
                    VariableChangeKind.Modified,
                    OldValue: oldEntry.RawValue,
                    NewValue: newEntry.RawValue,
                    OldKind: oldEntry.ValueKind,
                    NewKind: newEntry.ValueKind));
            }
        }

        foreach (var (name, oldEntry) in oldVars.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!newVars.ContainsKey(name))
            {
                varChanges.Add(new VariableChange(
                    oldEntry.Name,
                    VariableChangeKind.Removed,
                    OldValue: oldEntry.RawValue,
                    NewValue: null,
                    OldKind: oldEntry.ValueKind,
                    NewKind: null));
            }
        }

        return new SnapshotDiff(
            previous?.Id,
            current.Id,
            current.Scope,
            pathChanges,
            varChanges);
    }

    public static string BuildSummary(EnvironmentSnapshot? previous, EnvironmentSnapshot current)
    {
        if (previous is null)
        {
            return $"Snapshot inicial ({current.Variables.Count} variáveis)";
        }

        var diff = Compare(previous, current);
        var parts = new List<string>();

        var addedPath = diff.PathChanges.Count(p => p.Kind == PathEntryDiffKind.Added);
        var removedPath = diff.PathChanges.Count(p => p.Kind == PathEntryDiffKind.Removed);
        var movedPath = diff.PathChanges.Count(p => p.Kind == PathEntryDiffKind.Moved);

        if (addedPath > 0 || removedPath > 0 || movedPath > 0)
        {
            var pathBits = new List<string>();
            if (addedPath > 0) pathBits.Add($"+{addedPath}");
            if (removedPath > 0) pathBits.Add($"-{removedPath}");
            if (movedPath > 0) pathBits.Add($"~{movedPath} movido(s)");
            parts.Add($"PATH ({string.Join(", ", pathBits)})");
        }

        if (diff.VariableChanges.Count > 0)
        {
            var names = diff.VariableChanges.Take(3).Select(v => v.Name);
            var suffix = diff.VariableChanges.Count > 3 ? $" +{diff.VariableChanges.Count - 3}" : "";
            parts.Add($"Vars: {string.Join(", ", names)}{suffix}");
        }

        return parts.Count > 0 ? string.Join(" | ", parts) : "Sem alterações";
    }
}
