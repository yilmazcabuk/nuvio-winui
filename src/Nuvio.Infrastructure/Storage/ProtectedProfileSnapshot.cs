using System.Security.Cryptography;
using System.Text.Json;
using Nuvio.Application.Profiles;

namespace Nuvio.Infrastructure.Storage;

public sealed class ProtectedProfileSnapshot<T>(string directory, string resource,
    Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect) : IProfileSnapshot<T> where T : class
{
    private const int Limit = 16 * 1024 * 1024;
    private readonly string path = Path.Combine(Path.GetFullPath(directory),
        resource.Length > 0 && resource.All(char.IsAsciiLetter) ? resource + ".bin" : throw new ArgumentException(nameof(resource)));
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false
    };

    public Task<T?> LoadAsync(CancellationToken ct) => Task.Run<T?>(() =>
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is 0 or > Limit) throw Invalid();
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            ct.ThrowIfCancellationRequested();
            var plain = unprotect(bytes);
            try { return JsonSerializer.Deserialize<T>(plain, Json) ?? throw Invalid(); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is CryptographicException or JsonException) { throw Invalid(); }
    }, ct);

    public Task SaveAsync(T state, CancellationToken ct) => Task.Run(() =>
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(state, Json);
        try
        {
            if (plain.Length > Limit) throw Invalid();
            var data = protect(plain);
            if (data.Length is 0 or > Limit) throw Invalid();
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, data);
                ct.ThrowIfCancellationRequested();
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
        }
        catch (CryptographicException) { throw Invalid(); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }, ct);

    private static InvalidDataException Invalid() => new("Cannot access protected profile data.");
}
