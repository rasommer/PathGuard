using System.Text.RegularExpressions;

namespace PathGuard.Core.Services;

public static partial class SensitiveVariablePolicy
{
    [GeneratedRegex(@"(?i)://[^/\s:@]+:[^/\s@]+@")]
    private static partial Regex UrlCredentialsPattern();

    [GeneratedRegex(@"(?i)(?:password|pwd|pass)\s*=\s*[^;,\s]+")]
    private static partial Regex ConnectionStringPasswordPattern();

    public static bool IsSensitive(string variableName)
    {
        ArgumentNullException.ThrowIfNull(variableName);

        return variableName.Contains("PASSWORD", StringComparison.OrdinalIgnoreCase) ||
               variableName.Equals("TOKEN", StringComparison.OrdinalIgnoreCase) ||
               variableName.EndsWith("_TOKEN", StringComparison.OrdinalIgnoreCase) ||
               variableName.Equals("SECRET", StringComparison.OrdinalIgnoreCase) ||
               variableName.EndsWith("_SECRET", StringComparison.OrdinalIgnoreCase) ||
               variableName.Equals("KEY", StringComparison.OrdinalIgnoreCase) ||
               variableName.EndsWith("_KEY", StringComparison.OrdinalIgnoreCase);
    }

    public static string MaskValue(string variableName, string value, bool revealSensitiveValues) =>
        !revealSensitiveValues && (IsSensitive(variableName) || ContainsEmbeddedCredentials(value))
            ? "[oculto]"
            : value;

    public static bool ContainsEmbeddedCredentials(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return UrlCredentialsPattern().IsMatch(value) || ConnectionStringPasswordPattern().IsMatch(value);
    }
}
