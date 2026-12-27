using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Nuvio.Application.Downloads;
using Nuvio.Domain.Downloads;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Infrastructure.Downloads;

internal sealed class DirectTransfer(DownloadFiles files, HttpMessageHandler? handler) : IDownloadEngine, ICaptionDownloader
{
    private readonly HttpClient client = new(handler ?? new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
    }) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 2 * 1024 * 1024 };

    public DownloadKind Kind => DownloadKind.Direct;

    public void Validate(string source)
    {
        if (!AddonStreamProvider.TryGetDirectUrl(source, out var url) ||
            Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant() is ".mpd" or ".m3u8" or ".m3u" or ".ism")
            throw new DownloadException("Choose a direct HTTPS video file or local HTTP file.");
    }

    public async Task<long> TransferAsync(DownloadRecord record, Func<DownloadCheckpoint, Task> checkpoint,
        CancellationToken ct)
    {
        Validate(record.Source);
        var path = files.Video(record.Item.Id);
        var saved = new DownloadCheckpoint(record.Item.Bytes, record.Item.Total, record.Validator);
        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return await ReceiveAsync(record.Source, path, saved, async update =>
                {
                    await checkpoint(update).ConfigureAwait(false);
                    saved = update;
                }, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (!ct.IsCancellationRequested && attempt < 4 &&
                e is (HttpRequestException or TaskCanceledException or HttpIOException or EndOfStreamException))
            {
                await Task.Delay(1000 << attempt, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task<long> ReceiveAsync(string url, string path, DownloadCheckpoint saved,
        Func<DownloadCheckpoint, Task> checkpoint, CancellationToken ct)
    {
        await using var output = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var resume = saved.Bytes > 0 && saved.Bytes <= output.Length && !string.IsNullOrEmpty(saved.Validator);
        while (true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.AcceptEncoding.ParseAdd("identity");
            if (resume)
            {
                request.Headers.Range = new RangeHeaderValue(saved.Bytes, null);
                request.Headers.IfRange = RangeConditionHeaderValue.Parse(saved.Validator!);
            }
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            var headers = response.Content.Headers;
            var length = headers.ContentLength;
            var range = headers.ContentRange;
            var validator = response.Headers.ETag is { IsWeak: false } tag ? tag.ToString() :
                headers.LastModified?.ToString("R");
            var partial = response.StatusCode == HttpStatusCode.PartialContent;
            if (resume && (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable ||
                partial && (range?.Unit != "bytes" || !ResumeRules.CanAppend(saved, output.Length,
                    range.From, range.To, range.Length, length, validator))))
            {
                // A mismatched or stale range gets one clean request without Range or If-Range.
                resume = false;
                continue;
            }
            if (ResumeRules.Transient((int)response.StatusCode)) throw new HttpRequestException();
            if (partial && !resume)
            {
                if (range?.Unit != "bytes" || range.From != 0 || range.Length == null || range.To != range.Length - 1 ||
                    length != null && length != range.Length) throw BadSource();
            }
            else if (!partial && response.StatusCode != HttpStatusCode.OK) throw BadSource();
            var type = headers.ContentType?.MediaType?.ToLowerInvariant();
            if (type != null && !type.StartsWith("video/", StringComparison.Ordinal) &&
                type is not ("application/octet-stream" or "application/x-matroska" or "binary/octet-stream"))
                throw BadSource();
            if (headers.ContentEncoding.Any(value => !value.Equals("identity", StringComparison.OrdinalIgnoreCase)))
                throw BadSource();
            var total = partial ? range!.Length : length;
            var start = resume && partial ? saved.Bytes : 0;
            if (start != 0) validator ??= saved.Validator;
            output.SetLength(start);
            output.Position = start;
            await checkpoint(new(start, total, validator)).ConfigureAwait(false);
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await CopyAsync(stream, output, total, validator, checkpoint, ct).ConfigureAwait(false);
            if (output.Position == 0 || output.Position != (total ?? output.Position)) throw new EndOfStreamException();
            return output.Position;
        }
    }

    private static DownloadException BadSource() => new("This source did not return a downloadable video.");

    private static async Task CopyAsync(Stream stream, FileStream output, long? total, string? validator,
        Func<DownloadCheckpoint, Task> checkpoint, CancellationToken ct)
    {
        var block = new byte[128 * 1024];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        long saved = output.Position;
        var last = Environment.TickCount64;
        async Task FlushAsync()
        {
            await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            await checkpoint(new(output.Position, total, validator)).ConfigureAwait(false);
            saved = output.Position;
            last = Environment.TickCount64;
        }
        try
        {
            while (true)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var read = await stream.ReadAsync(block, timeout.Token).ConfigureAwait(false);
                timeout.CancelAfter(Timeout.Infinite);
                if (read == 0) break;
                if (total != null && read > total - output.Position) throw BadSource();
                await output.WriteAsync(block.AsMemory(0, read), ct).ConfigureAwait(false);
                if (Environment.TickCount64 - last >= 500 || output.Position - saved >= 8 * 1024 * 1024)
                    await FlushAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            if (output.Position != saved) await FlushAsync().ConfigureAwait(false);
        }
    }

    public async Task SaveAsync(Guid id, string url, string language, CancellationToken ct)
    {
        var path = files.Caption(id, language);
        if (!AddonStreamProvider.TryGetDirectUrl(url, out var endpoint))
            throw new DownloadException("Use a direct HTTPS subtitle link or local HTTP link.");
        byte[] bytes;
        try { bytes = await client.GetByteArrayAsync(endpoint, ct).ConfigureAwait(false); }
        catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new DownloadException("Could not retrieve this subtitle file.");
        }
        var text = Encoding.UTF8.GetString(bytes);
        if (text.IndexOfAny(['\0', '\uFFFD']) >= 0 || !text.Contains(" --> ", StringComparison.Ordinal) ||
            text.TrimStart('\uFEFF', ' ', '\r', '\n').FirstOrDefault() is < '0' or > '9')
            throw new DownloadException("Choose UTF-8 SubRip (.srt) captions.");
        var temporary = files.Child($"{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, ct).ConfigureAwait(false);
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    public void Dispose() => client.Dispose();
}
