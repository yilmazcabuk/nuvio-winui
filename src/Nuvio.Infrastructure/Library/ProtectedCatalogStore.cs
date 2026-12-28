using System.Security.Cryptography;
using System.Text.Json;
using Nuvio.Application.Library;

namespace Nuvio.Infrastructure.Library;

/// <summary>Publish the provider setting and its metadata as one protected snapshot per profile.</summary>
public sealed class ProtectedCatalogStore(
    string profileDirectory, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect) : IProfileCatalogStore
{
    private const int MaxBytes = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };
    private readonly string path = Path.Combine(Path.GetFullPath(profileDirectory), "catalog.bin");

    // DPAPI and disk access are synchronous. Never wait for them on the WinUI thread.
    public Task<SavedCatalog?> ReadAsync(CancellationToken ct) => Task.Run(() =>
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
                var saved = JsonSerializer.Deserialize<SavedCatalog>(plain, Json);
                if (saved == null || saved.Others.Count >= 32 ||
                    saved.Others.Prepend(saved).Any(entry => entry == null ||
                        entry.Titles.Any(item => item == null) || entry.Catalogs.Any(row => row == null) ||
                        entry.Subtitles?.Resources.Any(rule => rule == null || rule.Types.Any(string.IsNullOrWhiteSpace) ||
                            rule.IdPrefixes.Any(string.IsNullOrWhiteSpace)) == true ||
                        entry.Slices.Any(slice => slice == null || slice.Count < 0) ||
                        entry.Slices.Count > 0 && entry.Slices.Sum(s => (long)s.Count) != entry.Titles.Count ||
                        entry != saved && entry.Others.Count > 0)) throw InvalidCache();
                return saved;
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception e) when (e is CryptographicException or JsonException) { throw InvalidCache(); }
    }, ct);

    public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => Task.Run(() =>
    {
        if (catalog == null)
        {
            File.Delete(path);
            return;
        }

        var plain = JsonSerializer.SerializeToUtf8Bytes(catalog, Json);
        byte[] encrypted;
        try { encrypted = protect(plain); }
        catch (CryptographicException) { throw new IOException("Could not protect the add-on data."); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        if (encrypted.Length is 0 or > MaxBytes) throw InvalidCache();

        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var pending = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(pending, encrypted);
            ct.ThrowIfCancellationRequested();
            File.Move(pending, path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }, ct);

    private static InvalidDataException InvalidCache() => new("Could not read the protected add-on catalog.");
}
