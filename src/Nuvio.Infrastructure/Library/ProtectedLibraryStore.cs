using System.Security.Cryptography;
using System.Text.Json;
using Nuvio.Application.Library;
using Nuvio.Domain.Library;

namespace Nuvio.Infrastructure.Library;

/// <summary>Titles, pending revisions and the cursor are one protected, replaceable profile snapshot.</summary>
public sealed class ProtectedLibraryStore(
    string profileDirectory, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect) : ISavedLibraryStore
{
    private const int MaxBytes = 64 * 1024 * 1024;
    private static readonly SemaphoreSlim Writer = new(1, 1);
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };
    private readonly string directory = Path.GetFullPath(profileDirectory);

    private string FilePath(int slot) =>
        Path.Combine(directory, FormattableString.Invariant($"saved-library-{slot}.bin"));

    public Task<SavedLibraryState> ReadAsync(int slot, CancellationToken ct) =>
        Task.Run(() => Read(FilePath(slot), ct), ct);

    public Task<IDisposable> AcquireSyncAsync(int slot, CancellationToken ct) =>
        Task.Run(() => Acquire(FilePath(slot) + ".sync"), ct);

    private IDisposable Acquire(string path)
    {
        Directory.CreateDirectory(directory);
        return File.OpenHandle(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, FileOptions.DeleteOnClose);
    }

    public async Task<SavedLibraryState> EditAsync(
        int slot, Func<SavedLibraryState, SavedLibraryState> change, CancellationToken ct)
    {
        await Writer.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var path = FilePath(slot);
                using var lease = Acquire(path + ".lock");
                var current = Read(path, ct);
                var next = change(current);
                ct.ThrowIfCancellationRequested();
                if (!ReferenceEquals(current, next)) Save(path, next, ct);
                return next;
            }, ct).ConfigureAwait(false);
        }
        finally { Writer.Release(); }
    }

    private SavedLibraryState Read(string path, CancellationToken ct)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is 0 or > MaxBytes) throw InvalidCache();
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            ct.ThrowIfCancellationRequested();
            var plain = unprotect(bytes);
            try
            {
                var state = JsonSerializer.Deserialize<SavedLibraryState>(plain, Json) ?? throw InvalidCache();
                Validate(state);
                return state;
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (FileNotFoundException) { return SavedLibraryState.Empty; }
        catch (DirectoryNotFoundException) { return SavedLibraryState.Empty; }
        catch (Exception error) when (error is CryptographicException or JsonException) { throw InvalidCache(); }
    }

    private void Save(string path, SavedLibraryState state, CancellationToken ct)
    {
        Validate(state);
        var plain = JsonSerializer.SerializeToUtf8Bytes(state, Json);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var encrypted = protect(plain);
            if (encrypted.Length is 0 or > MaxBytes) throw InvalidCache();
            ct.ThrowIfCancellationRequested();
            using (var file = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(encrypted);
                file.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        catch (CryptographicException) { throw new IOException("Could not protect the saved library."); }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            File.Delete(temporary);
        }
    }

    private static void Validate(SavedLibraryState state)
    {
        if (state.Cursor < 0 || state.Revision < 0 ||
            state.Items.Any(pair => !SavedLibraryState.ValidTitle(pair.Value) || pair.Key != pair.Value.ContentId) ||
            state.Pending.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value < 1 || pair.Value > state.Revision))
            throw InvalidCache();
    }

    private static InvalidDataException InvalidCache() => new("The protected saved library is invalid.");
}
