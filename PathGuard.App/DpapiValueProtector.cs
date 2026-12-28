using System.Security.Cryptography;
using System.Text;
using PathGuard.Core.Storage;

namespace PathGuard.App;

public sealed class DpapiValueProtector : IValueProtector
{
    private const string Prefix = "PGDPAPI1:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PathGuard environment history v1");

    public bool IsProtected(string value) => value.StartsWith(Prefix, StringComparison.Ordinal);

    public string Protect(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var plaintext = Encoding.UTF8.GetBytes(value);
        try
        {
            var encrypted = ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);
            return Prefix + Convert.ToBase64String(encrypted);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public string Unprotect(string protectedValue)
    {
        ArgumentNullException.ThrowIfNull(protectedValue);
        if (!IsProtected(protectedValue))
        {
            throw new ArgumentException("O valor não está protegido pelo PathGuard.", nameof(protectedValue));
        }

        var encrypted = Convert.FromBase64String(protectedValue[Prefix.Length..]);
        var plaintext = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}
