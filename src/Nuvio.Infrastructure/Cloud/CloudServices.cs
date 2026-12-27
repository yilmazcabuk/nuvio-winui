using System.Security.Cryptography;
using System.Text.Json;
using Nuvio.Application.Cloud;
using Nuvio.Domain.Cloud;

namespace Nuvio.Infrastructure.Cloud;

public static class CloudServices
{
    public static CloudLibrary Create(string directory, int slot, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect,
        HttpMessageHandler? handler = null, TimeProvider? clock = null)
    {
        var time = clock ?? TimeProvider.System;
        return new(slot, new CloudStore(directory, slot, protect, unprotect), new CloudRemote(handler, time), time);
    }
}

internal sealed class CloudStore(string directory, int slot, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
    : ICloudStore
{
    private const int Limit = 24 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };
    private readonly string path = Path.Combine(Path.GetFullPath(directory), $"cloud-{slot}.bin");
    private long revision;
    private sealed record Snapshot(long Revision, CloudData Data);

    public Task<CloudData> ReadAsync(CancellationToken ct) => Task.Run(() =>
    {
        var saved = Load();
        revision = saved.Revision;
        return saved.Data;
    }, ct);

    private Snapshot Load()
    {
        try
        {
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is 0 or > Limit) throw new InvalidDataException();
            var raw = new byte[file.Length];
            file.ReadExactly(raw);
            var plain = unprotect(raw);
            try
            {
                var saved = JsonSerializer.Deserialize<Snapshot>(plain, Options) ?? throw new InvalidDataException();
                var accounts = saved.Data.Accounts;
                if (!Enum.IsDefined(saved.Data.Current) || accounts.Length > 2 ||
                    accounts.DistinctBy(a => a.Provider).Count() != accounts.Length ||
                    accounts.Any(a => a.Connection == Guid.Empty || !Enum.IsDefined(a.Provider) ||
                        a.Token.Length is < 1 or > 4096 || a.Token.Any(char.IsControl) ||
                        a.Files.Any(f => f.Provider != a.Provider || f.Kind == CloudKind.Cached || !Enum.IsDefined(f.Kind))))
                    throw new InvalidDataException();
                return saved;
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(0, new(CloudProvider.Torbox, []));
        }
    }

    public Task SaveAsync(CloudData state, CancellationToken ct) => Task.Run(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var lease = File.OpenHandle(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, FileOptions.DeleteOnClose);
        if (Load().Revision != revision) throw new CloudException("Cloud settings changed. Reopen this profile.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Snapshot(revision + 1, state), Options);
        var pending = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var protectedBytes = protect(bytes);
            if (protectedBytes.Length is 0 or > Limit) throw new InvalidDataException();
            File.WriteAllBytes(pending, protectedBytes);
            ct.ThrowIfCancellationRequested();
            File.Move(pending, path, true);
            revision++;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            File.Delete(pending);
        }
    }, ct);
}
