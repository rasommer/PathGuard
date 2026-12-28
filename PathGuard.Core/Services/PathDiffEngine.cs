using System.Text.RegularExpressions;
using PathGuard.Core.Models;

namespace PathGuard.Core.Services;

public static partial class PathDiffEngine
{
    [GeneratedRegex(@"%[^%]+%")]
    private static partial Regex EnvVarPattern();

    public static IReadOnlyList<string> SplitPath(string? rawPath)
    {
        if (string.IsNullOrEmpty(rawPath))
        {
            return Array.Empty<string>();
        }

        return rawPath.Split(';');
    }

    public static string NormalizeEntry(string rawEntry)
    {
        if (string.IsNullOrWhiteSpace(rawEntry))
        {
            return string.Empty;
        }

        var trimmed = rawEntry.Trim();
        if (trimmed.Length >= 2 && trimmed.StartsWith('"') && trimmed.EndsWith('"'))
        {
            trimmed = trimmed[1..^1].Trim();
        }

        // Preserve drive roots like "C:\" and UNC roots like "\\server\share\"
        if (trimmed.Length > 3 && trimmed.EndsWith('\\') && !trimmed.EndsWith(":\\", StringComparison.Ordinal))
        {
            // Keep UNC root "\\server\share" intact if it has only two segments
            if (trimmed.StartsWith(@"\\", StringComparison.Ordinal))
            {
                var withoutLeading = trimmed[2..].TrimEnd('\\');
                var segments = withoutLeading.Split('\\', StringSplitOptions.RemoveEmptyEntries);
                if (segments.Length > 2)
                {
                    trimmed = trimmed.TrimEnd('\\');
                }
            }
            else
            {
                trimmed = trimmed.TrimEnd('\\');
            }
        }

        return trimmed;
    }

    public static IReadOnlyList<PathEntryChange> ComputePathDiff(string? oldRawPath, string? newRawPath)
    {
        var oldEntries = SplitPath(oldRawPath);
        var newEntries = SplitPath(newRawPath);

        var oldNorm = oldEntries.Select(NormalizeEntry).ToArray();
        var newNorm = newEntries.Select(NormalizeEntry).ToArray();

        // Match occurrences in order so duplicates (e.g. A;B;A) are tracked deterministically.
        var unmatchedOldIndices = new Dictionary<string, Queue<int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < oldNorm.Length; i++)
        {
            if (!unmatchedOldIndices.TryGetValue(oldNorm[i], out var queue))
            {
                queue = new Queue<int>();
                unmatchedOldIndices[oldNorm[i]] = queue;
            }
            queue.Enqueue(i);
        }

        var matchedOld = new bool[oldEntries.Count];
        var matchedNewToOld = new int?[newEntries.Count];

        for (int j = 0; j < newNorm.Length; j++)
        {
            if (unmatchedOldIndices.TryGetValue(newNorm[j], out var queue) && queue.Count > 0)
            {
                var oldIdx = queue.Dequeue();
                matchedOld[oldIdx] = true;
                matchedNewToOld[j] = oldIdx;
            }
        }

        var changes = new List<PathEntryChange>(oldEntries.Count + newEntries.Count);

        for (int j = 0; j < newEntries.Count; j++)
        {
            var oldIdx = matchedNewToOld[j];
            if (oldIdx is null)
            {
                changes.Add(new PathEntryChange(
                    newEntries[j],
                    newNorm[j],
                    PathEntryDiffKind.Added,
                    OldIndex: null,
                    NewIndex: j));
            }
            else
            {
                var kind = oldIdx.Value == j ? PathEntryDiffKind.Unchanged : PathEntryDiffKind.Moved;
                changes.Add(new PathEntryChange(
                    newEntries[j],
                    newNorm[j],
                    kind,
                    OldIndex: oldIdx.Value,
                    NewIndex: j));
            }
        }

        for (int i = 0; i < oldEntries.Count; i++)
        {
            if (!matchedOld[i])
            {
                changes.Add(new PathEntryChange(
                    oldEntries[i],
                    oldNorm[i],
                    PathEntryDiffKind.Removed,
                    OldIndex: i,
                    NewIndex: null));
            }
        }

        return changes;
    }

    public static string BuildPathString(IEnumerable<string> entries) =>
        string.Join(';', entries);

    public static IReadOnlyList<PathDiagnostic> DiagnosePath(
        string? rawPath,
        RegistryValueKindType pathKind,
        Func<string, bool>? directoryExists = null)
    {
        var diagnostics = new List<PathDiagnostic>();
        var entries = SplitPath(rawPath);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (pathKind == RegistryValueKindType.String && !string.IsNullOrEmpty(rawPath) && EnvVarPattern().IsMatch(rawPath))
        {
            diagnostics.Add(new PathDiagnostic(
                "PATH",
                "Warning",
                "PATH contém %VARIAVEL% mas está salvo como REG_SZ (não expande automaticamente no Windows; deveria ser REG_EXPAND_SZ)."));
        }

        foreach (var raw in entries)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                diagnostics.Add(new PathDiagnostic(
                    "(vazio)",
                    "Warning",
                    "Entrada vazia no PATH (ex.: ';;' ou ';' sobrando no final)."));
                continue;
            }

            var norm = NormalizeEntry(raw);
            if (!seen.Add(norm))
            {
                diagnostics.Add(new PathDiagnostic(
                    raw,
                    "Info",
                    "Entrada duplicada no PATH."));
            }

            if (directoryExists is not null)
            {
                var expanded = Environment.ExpandEnvironmentVariables(norm);
                if (!EnvVarPattern().IsMatch(expanded) && !directoryExists(expanded))
                {
                    diagnostics.Add(new PathDiagnostic(
                        raw,
                        "Warning",
                        "Diretório não encontrado no disco."));
                }
            }
        }

        return diagnostics;
    }
}
