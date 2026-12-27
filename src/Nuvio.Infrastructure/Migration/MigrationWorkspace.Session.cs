using Nuvio.Application.Migration;
using Nuvio.Domain.Migration;

namespace Nuvio.Infrastructure.Migration;

public sealed partial class MigrationWorkspace
{
    private static int SessionLimit(string name)
    {
        const int mebibyte = 1024 * 1024;
        if (name == SessionRecovery.ArchiveName) return 2 * mebibyte;
        const string prefix = "session-";
        if (name.Length != prefix.Length + 64 || !name.StartsWith(prefix, StringComparison.Ordinal) ||
            !name.Skip(prefix.Length).All(char.IsAsciiHexDigitLower))
            throw new MigrationException("Invalid session copy name.");
        return mebibyte;
    }

    Task<byte[]> ISessionCopyStorage.ReadCiphertextAsync(string directory, string name, CancellationToken ct)
    {
        var limit = SessionLimit(name);
        return ReadAsync(Path.Combine(ExistingDirectory(directory), name), limit, ct);
    }

    Task ISessionCopyStorage.PublishCiphertextAsync(
        string source, string destination, string name, byte[] ciphertext, CancellationToken ct) =>
        PublishAsync(source, destination, async stage =>
        {
            var limit = SessionLimit(name);
            if (ciphertext.Length == 0 || ciphertext.Length > limit)
                throw new MigrationException("Invalid session copy size.");
            var path = Path.Combine(stage, name);
            await using (var file = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await file.WriteAsync(ciphertext, ct).ConfigureAwait(false);
            var check = await ReadAsync(path, limit, ct).ConfigureAwait(false);
            if (!check.SequenceEqual(ciphertext)) throw new MigrationException("The encrypted copy did not match.");
        }, ct);
}
