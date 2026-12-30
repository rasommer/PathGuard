#if WINDOWS
using Microsoft.Win32;
using PathGuard.App;
using PathGuard.Core.Models;

namespace PathGuard.Core.Tests;

public sealed class EnvironmentRegistryServiceTests
{
    [Theory]
    [InlineData(RegistryValueKindType.String, RegistryValueKind.String)]
    [InlineData(RegistryValueKindType.ExpandString, RegistryValueKind.ExpandString)]
    public void SetVariable_PreservesRegistryValueKind(
        RegistryValueKindType sourceKind,
        RegistryValueKind expectedRegistryKind)
    {
        var subKeyPath = $@"Software\PathGuardTests\{Guid.NewGuid():N}";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(subKeyPath, writable: true);
            Assert.NotNull(key);

            EnvironmentRegistryService.SetVariable(
                key,
                new EnvironmentVariableEntry("TEST_VALUE", "%USERPROFILE%\\PathGuard", sourceKind));

            Assert.Equal(expectedRegistryKind, key.GetValueKind("TEST_VALUE"));
            Assert.Equal("%USERPROFILE%\\PathGuard", key.GetValue(
                "TEST_VALUE",
                null,
                RegistryValueOptions.DoNotExpandEnvironmentNames));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
        }
    }
}
#endif
