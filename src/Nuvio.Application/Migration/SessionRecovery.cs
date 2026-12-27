using System.Security.Cryptography;
using System.Text;
using Nuvio.Domain.Migration;

namespace Nuvio.Application.Migration;

public interface ISessionCopyStorage
{
    Task<byte[]> ReadCiphertextAsync(string directory, string name, CancellationToken ct);
    Task PublishCiphertextAsync(string source, string destination, string name, byte[] ciphertext, CancellationToken ct);
}

public interface ISessionCopyProtection
{
    byte[] SealSession(string name, byte[] ciphertext);
    byte[] RecoverSession(string name, byte[] archive);
}

/// <summary>A separate offline recovery operation. No session is returned to the application or guest.</summary>
public sealed class SessionRecovery(ISessionCopyStorage files, ISessionCopyProtection protection)
{
    public const string ArchiveName = "session-copy.bin";

    // Kotlin hashes the exact UTF-8 backend URL, including case and a possible trailing slash.
    private static string NameFor(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 2048 || url.Any(char.IsWhiteSpace) ||
            url.Any(char.IsControl) || url.IndexOfAny(['\\', '@', '?', '#']) >= 0 ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host) ||
            !(uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
            throw new MigrationException("Provide the exact HTTPS backend URL without credentials, query or fragment.");
        return "session-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
    }

    public async Task BackupAsync(string source, string backendUrl, string destination, CancellationToken ct = default)
    {
        var name = NameFor(backendUrl);
        var ciphertext = await ReadAsync(source, name, ct).ConfigureAwait(false);
        byte[] archive;
        try
        {
            archive = protection.SealSession(name, ciphertext);
            if (!protection.RecoverSession(name, archive).AsSpan().SequenceEqual(ciphertext))
                throw RecoveryFailed();
        }
        catch (CryptographicException) { throw RecoveryFailed(); }
        await files.PublishCiphertextAsync(source, destination, ArchiveName, archive, ct).ConfigureAwait(false);
    }

    public async Task RollbackAsync(string source, string backendUrl, string destination, CancellationToken ct = default)
    {
        var name = NameFor(backendUrl);
        var archive = await ReadAsync(source, ArchiveName, ct).ConfigureAwait(false);
        byte[] ciphertext;
        try { ciphertext = protection.RecoverSession(name, archive); }
        catch (CryptographicException) { throw RecoveryFailed(); }
        await files.PublishCiphertextAsync(source, destination, name, ciphertext, ct).ConfigureAwait(false);
    }

    private async Task<byte[]> ReadAsync(string source, string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try { return await files.ReadCiphertextAsync(source, name, ct).ConfigureAwait(false); }
        catch (FileNotFoundException) { throw RecoveryFailed(); }
    }

    private static MigrationException RecoveryFailed() =>
        new("Cannot verify the encrypted copy for this Windows user and backend. Sign in again.");
}
