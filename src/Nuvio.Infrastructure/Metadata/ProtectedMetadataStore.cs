using System.Security.Cryptography;
using System.Text.Json;
using Nuvio.Application.Details;

namespace Nuvio.Infrastructure.Metadata;

/// <summary>Independent, replaceable snapshots. Provider addresses never become file names.</summary>
public sealed class ProtectedMetadataStore(string directory, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
    : IMetadataStore
{
    private const int Limit = 8 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };
    private readonly string folder = Path.Combine(Path.GetFullPath(directory), "Metadata", "v1");
    private sealed record Snapshot<T>(string Id, T Data);

    private static string Id(MetadataKey key, string section)
    {
        byte[] input = JsonSerializer.SerializeToUtf8Bytes(new { key, section });
        try { return Convert.ToHexString(SHA256.HashData(input)); }
        finally { CryptographicOperations.ZeroMemory(input); }
    }

    private void CheckDirectory()
    {
        for (var path = new DirectoryInfo(folder); path != null; path = path.Parent)
            if (path.Exists && path.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Unavailable cache location.");
    }

    public Task<T?> ReadAsync<T>(MetadataKey key, string section, CancellationToken ct) where T : class => Task.Run(() =>
    {
        var id = Id(key, section);
        try
        {
            CheckDirectory();
            var file = new FileInfo(Path.Combine(folder, id + ".bin"));
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is <= 0 or > Limit) return null;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            ct.ThrowIfCancellationRequested();
            var plain = unprotect(bytes);
            try
            {
                var snapshot = JsonSerializer.Deserialize<Snapshot<T>>(plain, Options);
                if (snapshot?.Id != id) return null;
                if (snapshot.Data is DetailResult result)
                    return (result with { Data = CreditText.Restore(result.Data) }) as T;
                return snapshot.Data;
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (Exception error) when (error is CryptographicException or JsonException or FileNotFoundException)
        {
            return null;
        }
    }, ct);

    public Task WriteAsync<T>(MetadataKey key, string section, T value, CancellationToken ct) where T : class => Task.Run(() =>
    {
        CheckDirectory();
        var id = Id(key, section);
        var plain = JsonSerializer.SerializeToUtf8Bytes(new Snapshot<T>(id, value), Options);
        byte[] bytes;
        try { bytes = protect(plain); }
        catch (CryptographicException) { throw new IOException("Could not protect title details."); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        if (bytes.Length is <= 0 or > Limit) throw new InvalidDataException("Metadata exceeds cache size.");

        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                output.Write(bytes);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, Path.Combine(folder, id + ".bin"), overwrite: true);
        }
        finally { File.Delete(temp); }
    }, ct);
}
