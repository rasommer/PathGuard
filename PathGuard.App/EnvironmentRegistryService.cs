using Microsoft.Win32;
using PathGuard.Core.Models;

namespace PathGuard.App;

public sealed class EnvironmentRegistryService
{
    private const string UserEnvironmentPath = "Environment";
    private const string MachineEnvironmentPath = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    public IReadOnlyList<EnvironmentVariableEntry> Capture(EnvironmentScope scope)
    {
        using var key = scope == EnvironmentScope.User
            ? Registry.CurrentUser.OpenSubKey(UserEnvironmentPath, writable: false)
            : Registry.LocalMachine.OpenSubKey(MachineEnvironmentPath, writable: false);

        if (key is null)
        {
            throw new InvalidOperationException("Não foi possível abrir a chave de variáveis de ambiente do Windows.");
        }

        var variables = new List<EnvironmentVariableEntry>();
        foreach (var name in key.GetValueNames())
        {
            var kind = key.GetValueKind(name);
            var valueKind = kind switch
            {
                RegistryValueKind.String => RegistryValueKindType.String,
                RegistryValueKind.ExpandString => RegistryValueKindType.ExpandString,
                _ => RegistryValueKindType.Unknown
            };

            if (kind is RegistryValueKind.String or RegistryValueKind.ExpandString)
            {
                var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString();
                if (value is not null)
                {
                    variables.Add(new EnvironmentVariableEntry(name, value, valueKind));
                }
            }
        }

        return variables
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public void Restore(EnvironmentScope scope, IReadOnlyCollection<EnvironmentVariableEntry> desiredVariables)
    {
        using var key = scope == EnvironmentScope.User
            ? Registry.CurrentUser.OpenSubKey(UserEnvironmentPath, writable: true)
            : Registry.LocalMachine.OpenSubKey(MachineEnvironmentPath, writable: true);

        if (key is null)
        {
            throw new InvalidOperationException("Não foi possível abrir a chave para restauração. Para variáveis da máquina, execute o PathGuard como administrador.");
        }

        var desiredNames = new HashSet<string>(
            desiredVariables.Select(v => v.Name),
            StringComparer.OrdinalIgnoreCase);

        foreach (var name in key.GetValueNames())
        {
            if (!desiredNames.Contains(name))
            {
                key.DeleteValue(name, throwOnMissingValue: false);
            }
        }

        foreach (var variable in desiredVariables)
        {
            var kind = variable.ValueKind switch
            {
                RegistryValueKindType.String => RegistryValueKind.String,
                RegistryValueKindType.ExpandString => RegistryValueKind.ExpandString,
                _ => RegistryValueKind.String
            };
            key.SetValue(variable.Name, variable.RawValue, kind);
        }

        BroadcastEnvironmentChange();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool SendMessageTimeout(
        nint hWnd,
        int msg,
        nint wParam,
        string lParam,
        int flags,
        int timeout,
        out nint result);

    private static void BroadcastEnvironmentChange()
    {
        const int hwndBroadcast = 0xffff;
        const int wmSettingchange = 0x001A;
        const int smtoAbortifhung = 0x0002;
        SendMessageTimeout(hwndBroadcast, wmSettingchange, 0, "Environment", smtoAbortifhung, 5000, out _);
    }
}
