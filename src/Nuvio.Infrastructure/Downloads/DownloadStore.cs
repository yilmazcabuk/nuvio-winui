using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Nuvio.Application.Downloads;
using Nuvio.Domain.Downloads;

namespace Nuvio.Infrastructure.Downloads;

internal sealed class DownloadStore(DownloadFiles files, int slot, Func<byte[], byte[]> protect,
    Func<byte[], byte[]> unprotect) : IDownloadStore
{
    private const int MaxSize = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };
    private SafeFileHandle? lease;

    public string GetFolder()
    {
        files.EnsureDirectory();
        return files.Root;
    }

    public Task<DownloadRecord[]> OpenAsync(CancellationToken ct) => Task.Run(() =>
    {
        files.EnsureDirectory();
        lease ??= File.OpenHandle(files.Child("queue.lock"), FileMode.OpenOrCreate, FileAccess.Write,
            FileShare.None, FileOptions.DeleteOnClose);
        byte[] encrypted;
        try
        {
            using var stream = File.OpenRead(files.Child("queue.bin"));
            if (stream.Length is 0 or > MaxSize) throw InvalidQueue();
            encrypted = new byte[stream.Length];
            stream.ReadExactly(encrypted);
        }
        catch (FileNotFoundException) { return Array.Empty<DownloadRecord>(); }

        var data = unprotect(encrypted);
        try
        {
            ct.ThrowIfCancellationRequested();
            var records = JsonSerializer.Deserialize<DownloadRecord[]>(data, Json) ?? throw InvalidQueue();
            Validate(records);
            return records;
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }, ct);

    private static InvalidDataException InvalidQueue() => new("Invalid downloads data.");

    private void Validate(DownloadRecord[] records)
    {
        var seen = new HashSet<Guid>();
        foreach (var record in records)
        {
            if (record?.Item is not { } item || item.Session?.ProfileId != slot || item.Id == Guid.Empty ||
                !seen.Add(item.Id) || !Enum.IsDefined(item.Status) || !Enum.IsDefined(item.Kind) ||
                string.IsNullOrWhiteSpace(record.Source) || item.Bytes < 0 || item.Total < item.Bytes ||
                item.Status == DownloadStatus.Completed && (item.Bytes == 0 || item.Bytes != item.Total))
                throw InvalidQueue();
        }
    }

    public Task SaveAsync(DownloadRecord[] records, CancellationToken ct) => Task.Run(() =>
    {
        Validate(records);
        var plain = JsonSerializer.SerializeToUtf8Bytes(records, Json);
        var temporary = files.Child($"{Guid.NewGuid():N}.tmp");
        try
        {
            var data = protect(plain);
            if (data.Length is 0 or > MaxSize) throw InvalidQueue();
            using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, files.Child("queue.bin"), true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            File.Delete(temporary);
        }
    }, ct);

    public Task DeleteAsync(Guid id) => Task.Run(() => files.Delete(id));

    public Task<string?> PlaybackPathAsync(Download item, CancellationToken ct) => Task.Run(() =>
    {
        var path = files.Video(item.Id);
        var video = new FileInfo(path);
        return video.Exists && video.Length == item.Bytes ? path : null;
    }, ct);

    public void Dispose() => lease?.Dispose();
}
