using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Xml;
using Nuvio.Application.Downloads;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Usenet;
using Nuvio.Infrastructure.Downloads;

namespace Nuvio.Infrastructure.Usenet;

internal sealed class UsenetEngine(DownloadFiles files) : IUsenetEngine
{
    private readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        MaxResponseContentBufferSize = 4 * 1024 * 1024, Timeout = TimeSpan.FromSeconds(20)
    };

    public DownloadKind Kind => DownloadKind.Usenet;
    public string Encode(UsenetSource source) => JsonSerializer.Serialize(source);
    public void Validate(string source) => Decode(source);

    private static UsenetSource Decode(string encoded)
    {
        var source = JsonSerializer.Deserialize<UsenetSource>(encoded) ?? throw new InvalidDataException();
        var server = source.Server;
        if (Uri.CheckHostName(server.Host) == UriHostNameType.Unknown || server.Port is < 1 or > 65535 ||
            !server.Tls && !(IPAddress.TryParse(server.Host, out var ip) && IPAddress.IsLoopback(ip)) ||
            server.User.Length > 256 || server.Password.Length > 512 ||
            server.User.Any(char.IsControl) || server.Password.Any(char.IsControl))
            throw new DownloadException("Choose a valid news server with TLS.", DownloadInput.NewsServer);
        if (source.Releases.Length is 0 or > 50 || source.Selected < 0 || source.Selected >= source.Releases.Length ||
            source.Releases.Any(item => item.Url.Length > 8192 || item.Url.IndexOfAny(['#','\\']) >= 0 ||
                !Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
                !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback)))
            throw new DownloadException("Supply up to 50 HTTPS NZB links.", DownloadInput.NzbLinks);
        return source;
    }

    public async Task<long> TransferAsync(DownloadRecord record, Func<DownloadCheckpoint,Task> checkpoint, CancellationToken ct)
    {
        var source = Decode(record.Source);
        var remaining = TimeSpan.FromMinutes(2);
        var first = true;
        foreach (var release in source.Attempts())
        {
            ct.ThrowIfCancellationRequested();
            if (remaining <= TimeSpan.Zero) break;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var allowance = TimeSpan.FromSeconds(!source.AllowFallback ? 120 : first ? 60 : 30);
            first = false;
            limit.CancelAfter(remaining < allowance ? remaining : allowance);
            var preparing = Stopwatch.StartNew();
            try
            {
                var input = await client.GetByteArrayAsync(release.Url, limit.Token).ConfigureAwait(false);
                var nzb = Nzb.Read(input);
                using var connection = new NewsConnection();
                await connection.ConnectAsync(source.Server, limit.Token).ConfigureAwait(false);
                preparing.Stop();
                limit.CancelAfter(Timeout.Infinite);
                return await ReceiveAsync(record, checkpoint, nzb, connection, ct).ConfigureAwait(false);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && error is
                (InvalidDataException or HttpRequestException or XmlException or FormatException or
                OverflowException or OperationCanceledException))
            {
                remaining -= preparing.Elapsed;
            }
        }
        throw new DownloadException("No usable release. Choose an NZB with a complete, unarchived yEnc video.");
    }

    private async Task<long> ReceiveAsync(DownloadRecord record, Func<DownloadCheckpoint,Task> checkpoint,
        Nzb nzb, NewsConnection connection, CancellationToken ct)
    {
        await using var output = new FileStream(files.Video(record.Item.Id), FileMode.OpenOrCreate, FileAccess.Write,
            FileShare.None, 65536, FileOptions.Asynchronous);
        var prefix = nzb.Identity + ":";
        var resume = record.Validator != null && record.Validator.StartsWith(prefix,StringComparison.Ordinal) &&
            record.Item.Bytes <= output.Length && record.Item.Total >= record.Item.Bytes;
        var start = resume && int.TryParse(record.Validator!.AsSpan(prefix.Length),out var index) &&
            index > 0 && index <= nzb.Parts.Length ? index : 0;
        output.SetLength(start > 0 ? record.Item.Bytes : 0);
        output.Position = output.Length;
        long? total = start > 0 ? record.Item.Total : null;
        await checkpoint(new(output.Position,total,prefix + start)).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        for(int i=start;i<nzb.Parts.Length;i++)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var segment = await connection.SegmentAsync(nzb.Parts[i],output.Position,timeout.Token).ConfigureAwait(false);
            if (total != null && segment.Total != total) throw new InvalidDataException();
            total = segment.Total;
            await output.WriteAsync(segment.Data,ct).ConfigureAwait(false);
            await output.FlushAsync(ct).ConfigureAwait(false);
            await checkpoint(new(output.Position,total,prefix + (i+1))).ConfigureAwait(false);
        }
        if (output.Position != total) throw new InvalidDataException();
        return output.Position;
    }

    public void Dispose() => client.Dispose();
}
