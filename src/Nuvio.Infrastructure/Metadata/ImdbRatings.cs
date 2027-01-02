using System.Globalization;
using System.IO.Compression;
using System.Text;
using Nuvio.Application.Details;

namespace Nuvio.Infrastructure.Metadata;

/// <summary>Read missing scores locally from IMDb's daily personal-use dataset.</summary>
public sealed class ImdbRatings(string directory, HttpClient client, TimeProvider clock) : IImdbRatings
{
    private const string Source = "https://datasets.imdbws.com/title.ratings.tsv.gz";
    private readonly string path = Path.Combine(directory, "title.ratings.tsv.gz");
    private readonly SemaphoreSlim gate = new(1);
    private DateTimeOffset retryAfter;

    public Task<float?> FindAsync(string imdbId, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromCanceled<float?>(ct);
        if (imdbId.Length is < 9 or > 12 || !imdbId.StartsWith("tt", StringComparison.Ordinal) ||
            !imdbId.Skip(2).All(char.IsAsciiDigit)) return Task.FromResult<float?>(null);
        // Changing slides cancels this wait without restarting an in-flight device-wide download.
        return Task.Run(() => LookupAsync(imdbId, ct), ct).WaitAsync(ct);
    }

    private async Task<float?> LookupAsync(string imdbId, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ReadOrRefreshAsync(imdbId, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
        finally { gate.Release(); }
    }

    private async Task<float?> ReadOrRefreshAsync(string id, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var file = new FileInfo(path);
        if (now >= retryAfter && (!file.Exists || file.LastWriteTimeUtc <= now.AddDays(-1) || file.LastWriteTimeUtc > now))
        {
            try
            {
                // The request is identical for every title. Never send a library ID or provider URL.
                var bytes = await client.GetByteArrayAsync(Source).ConfigureAwait(false);
                using var input = new MemoryStream(bytes);
                var rating = Read(input, id, CancellationToken.None);
                Directory.CreateDirectory(directory);
                var temp = $"{path}.{Guid.NewGuid():N}.tmp";
                try
                {
                    await File.WriteAllBytesAsync(temp, bytes).ConfigureAwait(false);
                    File.Move(temp, path, overwrite: true);
                }
                finally { File.Delete(temp); }
                return rating;
            }
            catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException
                or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException) { }
            retryAfter = now.AddMinutes(15);
        }

        if (!file.Exists || file.Length > 16 * 1024 * 1024 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        using var saved = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Read(saved, id, ct);
    }

    // Scan complete rows in bounded blocks instead of allocating a string per title or keeping a full index.
    private static float? Read(Stream input, string id, CancellationToken ct)
    {
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        var key = Encoding.ASCII.GetBytes("\n" + id + "\t");
        var buffer = new byte[64 * 1024];
        int carry = 0, total = 0;
        float? result = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var count = gzip.ReadAtLeast(buffer.AsSpan(carry), buffer.Length - carry, throwOnEndOfStream: false);
            var block = buffer.AsSpan(0, carry + count);
            if (total == 0 && !block.StartsWith("tconst\taverageRating\tnumVotes"u8)) throw new InvalidDataException();
            total += count;
            if (total > 64 * 1024 * 1024) throw new InvalidDataException();
            var end = block.Length == buffer.Length ? block.LastIndexOf((byte)'\n') : block.Length;
            if (end <= 0) throw new InvalidDataException();
            var start = block[..end].IndexOf(key);
            if (start >= 0)
            {
                var row = block[(start + key.Length)..end];
                var tab = row.IndexOfAny((byte)'\t', (byte)'\n');
                if (tab > 0 && row[tab] == '\t' && float.TryParse(row[..tab], NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var score) && score is > 0 and <= 10)
                    result = score;
            }
            if (end == block.Length) return result;
            carry = block.Length - end;
            block[end..].CopyTo(buffer);
        }
    }
}
