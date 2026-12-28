using System.Security.Cryptography;
using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;

namespace Nuvio.Infrastructure.Updates;

/// <summary>One private directory per download. Keep the handle used to hash the MSI through installer startup.</summary>
internal sealed class StagedUpdate(string path, FileStream handle) : IUpdatePackage
{
    private const string Prefix = "release-";
    private const int BufferSize = 128 * 1024;
    public string Path => path;
    private bool retained;

    public static async Task<IUpdatePackage> CreateAsync(string root, DesktopUpdate update, string expected,
        Stream body, IProgress<double>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var folder = Directory.CreateDirectory(root);
        if (Linked(folder)) throw new UpdateException(UpdateFailure.Download, "Choose a local updates folder.");
        RemoveExpired(folder);
        var stage = folder.CreateSubdirectory($"{Prefix}{Guid.NewGuid():N}");
        if (Linked(stage))
            throw new UpdateException(UpdateFailure.Download, "Could not create a private updates folder.");
        var path = System.IO.Path.Combine(stage.FullName, update.AssetName);
        var partial = path + ".part";
        FileStream? reader = null;
        var owned = partial;
        try
        {
            await WriteAsync(body, partial, update.SizeBytes, progress, ct).ConfigureAwait(false);
            File.Move(partial, path, overwrite: false);
            owned = path;
            if (Linked(new FileInfo(path))) throw new IOException();
            reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(reader, ct).ConfigureAwait(false));
            if (reader.Length != update.SizeBytes || !expected.Equals(actual, StringComparison.OrdinalIgnoreCase))
                throw new UpdateException(UpdateFailure.Checksum, "The Windows installer failed checksum verification.");
            progress?.Report(1);
            ct.ThrowIfCancellationRequested();
            return new StagedUpdate(path, reader);
        }
        catch
        {
            reader?.Dispose();
            Remove(stage, owned);
            throw;
        }
    }

    private static async Task WriteAsync(Stream body, string partial, long size, IProgress<double>? progress, CancellationToken ct)
    {
        await using var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = new byte[BufferSize];
        long received = 0;
        int reported = 0;
        while (true)
        {
            int count = await body.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (count == 0) break;
            received += count;
            if (received > size) throw WrongLength();
            await file.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            // Limit UI dispatches even if the server returns many short reads. Reserve 100% for verification.
            int percent = (int)(received * 100 / size);
            if (percent > reported && percent < 100)
            {
                reported = percent;
                progress?.Report(received / (double)size);
            }
        }
        if (received != size) throw WrongLength();
        await file.FlushAsync(ct).ConfigureAwait(false);

        static UpdateException WrongLength() =>
            new(UpdateFailure.Download, "The Windows installer download was incomplete or oversized.");
    }

    public void RetainForInstaller() => retained = true;

    public void Dispose()
    {
        handle.Dispose();
        if (!retained) Remove(new FileInfo(path).Directory!, path);
    }

    private static bool Linked(FileSystemInfo file) => (file.Attributes & FileAttributes.ReparsePoint) != 0;

    private static void Remove(DirectoryInfo stage, string path)
    {
        try
        {
            stage.Refresh();
            if (!stage.Exists || Linked(stage)) return;
            var file = new FileInfo(path);
            if (file.Exists && !Linked(file)) file.Delete();
            stage.Delete(recursive: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // The previous msiexec process may still need its MSI after the app exits. Only reclaim old single-file stages.
    private static void RemoveExpired(DirectoryInfo folder)
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);
        try
        {
            foreach (var stage in folder.EnumerateDirectories(Prefix + "*").Take(32))
            {
                if (!Guid.TryParseExact(stage.Name.AsSpan(Prefix.Length), "N", out _) ||
                    Linked(stage) || stage.LastWriteTimeUtc >= cutoff) continue;
                if (stage.EnumerateFileSystemInfos().Take(2).ToArray() is not [FileInfo file] ||
                    Linked(file) || file.LastWriteTimeUtc >= cutoff ||
                    !file.Name.StartsWith("Nuvio-Windows-x64-", StringComparison.Ordinal) ||
                    !file.Name.EndsWith(".msi", StringComparison.Ordinal)) continue;
                Remove(stage, file.FullName);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
