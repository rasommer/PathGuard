namespace PathGuard.Core.Services;

public static class SensitiveVariablePolicy
{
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
        IsSensitive(variableName) && !revealSensitiveValues ? "[oculto]" : value;
}
