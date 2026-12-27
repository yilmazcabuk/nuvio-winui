using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using Nuvio.Application.Accounts;

namespace Nuvio.Windows.Accounts;

/// <summary>One current-user DPAPI envelope for the last explicitly remembered account.</summary>
public sealed class DpapiSessionStore(string directory) : ISessionStore
{
    private readonly string root = Path.GetFullPath(directory);
    private const int MaxBytes = 65536;

    public ISessionLease Acquire()
    {
        try
        {
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "native-session-v1.dat");
            var handle = File.OpenHandle(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.None, FileOptions.DeleteOnClose);
            return new Lease(path, handle);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new AccountException("Cannot open the saved sign-in. Close other Nuvio windows or check folder permissions.");
        }
    }

    private sealed class Lease(string path, SafeFileHandle handle) : ISessionLease
    {
        public async Task<byte[]?> ReadAsync(CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(handle.IsClosed, this);
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    4096, FileOptions.Asynchronous);
                if (file.Length is <= 0 or > MaxBytes) throw Unreadable();
                var encrypted = new byte[(int)file.Length];
                await file.ReadExactlyAsync(encrypted, ct).ConfigureAwait(false);
                return Transform(encrypted, protect: false);
            }
            catch (FileNotFoundException) { return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Unreadable(); }
        }

        public async Task SaveAsync(byte[] data, CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(handle.IsClosed, this);
            ct.ThrowIfCancellationRequested();
            if (data.Length is <= 0 or > MaxBytes) throw SaveFailed();
            var encrypted = Transform(data, protect: true);
            if (encrypted.Length > MaxBytes) throw SaveFailed();
            var pending = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await file.WriteAsync(encrypted, ct).ConfigureAwait(false);
                    await file.FlushAsync(ct).ConfigureAwait(false);
                }
                ct.ThrowIfCancellationRequested();
                File.Move(pending, path, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw SaveFailed(); }
            finally
            {
                try { File.Delete(pending); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }

        public void Clear()
        {
            ObjectDisposedException.ThrowIf(handle.IsClosed, this);
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new AccountException("Cannot remove the saved sign-in. Check folder permissions.");
            }
        }

        public void Dispose() => handle.Dispose();
    }

    private static AccountException Unreadable() => new("The saved sign-in is unreadable for this Windows user.");
    private static AccountException SaveFailed() => new("Cannot securely save your sign-in on this computer.");

    private static readonly byte[] Purpose = "Nuvio.WinUI/native-session/v1"u8.ToArray();

    private static byte[] Transform(byte[] data, bool protect)
    {
        try { return DpapiProtector.Transform(data, Purpose, protect); }
        catch (CryptographicException) { throw protect ? SaveFailed() : Unreadable(); }
    }
}
