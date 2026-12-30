using System.Security.Cryptography;
using System.Text.Json;
using PathGuard.Core.Models;

namespace PathGuard.Core.Storage;

public sealed class SnapshotArchiveService
{
    private const int FormatVersion = 1;
    private const int SaltLength = 16;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int KeyLength = 32;
    private const int Pbkdf2Iterations = 600_000;
    private const long MaximumArchiveBytes = 64 * 1024 * 1024;

    public async Task ExportAsync(
        string filePath,
        IReadOnlyCollection<EnvironmentSnapshot> snapshots,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(snapshots);
        ValidatePassword(password);

        var plaintext = JsonSerializer.SerializeToUtf8Bytes(snapshots);
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, KeyLength);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagLength];
        byte[]? archiveBytes = null;

        try
        {
            if (plaintext.Length > MaximumArchiveBytes)
            {
                throw new InvalidDataException("Snapshot data exceeds the 64 MB archive size limit.");
            }

            using var aes = new AesGcm(key, TagLength);
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
            var archive = new SnapshotArchiveEnvelope(
                FormatVersion,
                Pbkdf2Iterations,
                Convert.ToBase64String(salt),
                Convert.ToBase64String(nonce),
                Convert.ToBase64String(tag),
                Convert.ToBase64String(ciphertext));
            archiveBytes = JsonSerializer.SerializeToUtf8Bytes(archive);
            if (archiveBytes.Length > MaximumArchiveBytes)
            {
                throw new InvalidDataException("Encrypted snapshot archive exceeds the 64 MB size limit.");
            }

            await File.WriteAllBytesAsync(filePath, archiveBytes, cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(ciphertext);
            if (archiveBytes is not null)
            {
                CryptographicOperations.ZeroMemory(archiveBytes);
            }
        }
    }

    public async Task<IReadOnlyList<EnvironmentSnapshot>> ImportAsync(
        string filePath,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ValidatePassword(password);

        var fileInfo = new FileInfo(filePath);
        if (!fileInfo.Exists)
        {
            throw new FileNotFoundException("Snapshot archive was not found.", filePath);
        }
        if (fileInfo.Length > MaximumArchiveBytes)
        {
            throw new InvalidDataException("Snapshot archive exceeds the 64 MB size limit.");
        }

        var archiveBytes = await File.ReadAllBytesAsync(filePath, cancellationToken);
        var plaintext = Array.Empty<byte>();
        var key = Array.Empty<byte>();
        try
        {
            var envelope = JsonSerializer.Deserialize<SnapshotArchiveEnvelope>(archiveBytes)
                ?? throw new InvalidDataException("Snapshot archive is empty or invalid.");
            if (envelope.Version != FormatVersion || envelope.Iterations != Pbkdf2Iterations)
            {
                throw new InvalidDataException("Snapshot archive format or key-derivation settings are not supported.");
            }

            var salt = Convert.FromBase64String(envelope.Salt);
            var nonce = Convert.FromBase64String(envelope.Nonce);
            var tag = Convert.FromBase64String(envelope.Tag);
            var ciphertext = Convert.FromBase64String(envelope.Ciphertext);
            if (salt.Length != SaltLength || nonce.Length != NonceLength || tag.Length != TagLength || ciphertext.Length > MaximumArchiveBytes)
            {
                throw new InvalidDataException("Snapshot archive contains invalid cryptographic data.");
            }

            key = Rfc2898DeriveBytes.Pbkdf2(password, salt, envelope.Iterations, HashAlgorithmName.SHA256, KeyLength);
            plaintext = new byte[ciphertext.Length];
            using var aes = new AesGcm(key, TagLength);
            aes.Decrypt(nonce, ciphertext, tag, plaintext);

            return JsonSerializer.Deserialize<List<EnvironmentSnapshot>>(plaintext)
                ?? throw new InvalidDataException("Snapshot archive does not contain a valid snapshot list.");
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("Snapshot archive contains invalid base64 data.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(archiveBytes);
            if (plaintext.Length > 0)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
            if (key.Length > 0)
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
    }

    private static void ValidatePassword(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (password.Length < 12)
        {
            throw new ArgumentException("Archive passwords must be at least 12 characters long.", nameof(password));
        }
    }

    private sealed record SnapshotArchiveEnvelope(
        int Version,
        int Iterations,
        string Salt,
        string Nonce,
        string Tag,
        string Ciphertext);
}
