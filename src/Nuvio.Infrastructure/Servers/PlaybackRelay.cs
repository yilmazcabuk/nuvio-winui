using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace Nuvio.Infrastructure.Servers;

/// <summary>A single private, seekable resource for the media player. Credentials stay in the fixed-origin HTTP client.</summary>
internal sealed class PlaybackRelay : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stopping = new();
    private readonly string path = "/" + Guid.NewGuid().ToString("N") + "/video";
    private readonly HttpClient client;
    private readonly Func<HttpMethod, HttpRequestMessage> request;
    private readonly Task serving;
    public string Source { get; }

    public PlaybackRelay(HttpClient client, Func<HttpMethod, HttpRequestMessage> request)
    {
        this.client = client;
        this.request = request;
        listener.Start(8);
        Source = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}{path}";
        serving = ServeAsync(stopping.Token);
    }

    private async Task ServeAsync(CancellationToken ct)
    {
        var connections = new List<Task>();
        try
        {
            while (true)
            {
                var socket = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                connections.RemoveAll(t => t.IsCompleted);
                if (connections.Count >= 8) socket.Dispose();
                else connections.Add(TransferAsync(socket, ct));
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException) { }
        finally
        {
            listener.Stop();
            await Task.WhenAll(connections).ConfigureAwait(false);
        }
    }

    private async Task TransferAsync(TcpClient peer, CancellationToken ct)
    {
        using var socket = peer;
        try
        {
            using var local = socket.GetStream();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            // Only accept GET or HEAD for this unguessable path. Never forward arbitrary client headers.
            var buffer = new byte[16384];
            int length = 0;
            while (length < buffer.Length)
            {
                int read = await local.ReadAsync(buffer.AsMemory(length), deadline.Token).ConfigureAwait(false);
                if (read == 0) return;
                length += read;
                if (buffer.AsSpan(0, length).EndsWith("\r\n\r\n"u8)) break;
            }
            if (length >= buffer.Length) return;
            string[] lines = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n");
            var line = lines[0].Split(' ');
            if (line.Length != 3 || line[0] is not ("GET" or "HEAD") || line[1] != path || line[2] is not ("HTTP/1.0" or "HTTP/1.1"))
                return;
            bool head = line[0] == "HEAD";
            using var outgoing = request(head ? HttpMethod.Head : HttpMethod.Get);
            outgoing.Headers.Accept.Clear();
            foreach (var header in lines.Skip(1))
            {
                if (!header.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)) continue;
                if (outgoing.Headers.Range != null || !RangeHeaderValue.TryParse(header[6..].Trim(), out var range) ||
                    range.Unit != "bytes" || range.Ranges.Count != 1) return;
                outgoing.Headers.Range = range;
            }
            using var response = await client.SendAsync(outgoing, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var headers = response.Content.Headers;
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent) ||
                headers.ContentType?.MediaType is "application/vnd.apple.mpegurl" or "application/x-mpegURL" or "text/html")
            {
                await local.WriteAsync("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), ct)
                    .ConfigureAwait(false);
                return;
            }
            string status = response.StatusCode == HttpStatusCode.OK ? "200 OK" : "206 Partial Content";
            var text = new StringBuilder($"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Type: application/octet-stream\r\n");
            if (headers.ContentLength is { } size) text.Append($"Content-Length: {size}\r\n");
            if (headers.ContentRange is { } part) text.Append($"Content-Range: {part}\r\n");
            if (headers.ContentRange != null || response.Headers.AcceptRanges.Contains("bytes"))
                text.Append("Accept-Ranges: bytes\r\n");
            await local.WriteAsync(Encoding.ASCII.GetBytes(text.Append("\r\n").ToString()), ct).ConfigureAwait(false);
            if (!head) await response.Content.CopyToAsync(local, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or HttpRequestException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The player closes prior connections when it seeks.
        }
    }

    public async ValueTask DisposeAsync()
    {
        stopping.Cancel();
        await serving.ConfigureAwait(false);
        stopping.Dispose();
    }
}
