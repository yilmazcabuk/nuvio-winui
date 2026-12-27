using System.Security.Cryptography;
using System.Text.Json;
using Nuvio.Application.Tracking;
using Nuvio.Domain.Tracking;

namespace Nuvio.Infrastructure.Tracking;

public sealed class ProtectedTrackingStore(string directory, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
    : ITrackingStore
{
    private const int Limit = 32 * 1024 * 1024;
    private readonly string path = Path.Combine(Path.GetFullPath(directory), "tracking.bin");
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true, AllowDuplicateProperties = false
    };

    public Task<TrackingData> ReadAsync(CancellationToken ct) => Task.Run(() =>
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is 0 or > Limit) throw Invalid();
            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            var plain = unprotect(bytes);
            try
            {
                var data = JsonSerializer.Deserialize<TrackingData>(plain, Json) ?? throw Invalid();
                if (data.Accounts.Length > 3 || data.Accounts.Any(a => a == null || !Enum.IsDefined(a.Provider) ||
                    a.Connection == Guid.Empty || a.Pending.Length > 500 || a.Pending.Any(e => e == null || e.IsReport ||
                    !Enum.IsDefined(e.Action) || !e.Title.ValidFor(a.Provider)) ||
                    a.Snapshot.Lists.Any(l => l == null || l.Titles.Any(t => t == null)) ||
                    a.Snapshot.Watched.Any(w => w == null) || a.Snapshot.Playback.Any(p => p == null)) ||
                    data.Accounts.DistinctBy(a => a.Provider).Count() != data.Accounts.Length ||
                    data.Source is { } source && data.Find(source) == null) throw Invalid();
                return data;
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (FileNotFoundException) { return TrackingData.Empty; }
        catch (DirectoryNotFoundException) { return TrackingData.Empty; }
        catch (Exception e) when (e is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
        { throw Invalid(); }
    }, ct);

    public Task SaveAsync(TrackingData state, CancellationToken ct) => Task.Run(() =>
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(state, Json);
        try
        {
            var content = protect(plain);
            if (content.Length is 0 or > Limit) throw Invalid();
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var pending = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllBytes(pending, content);
                ct.ThrowIfCancellationRequested();
                File.Move(pending, path, overwrite: true);
            }
            finally { File.Delete(pending); }
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException)
        { throw Invalid(); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }, ct);

    private static TrackingException Invalid() => new(TrackingFailure.Storage);
}
