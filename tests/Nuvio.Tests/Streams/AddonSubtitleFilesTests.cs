using System.IO.Compression;
using System.Net;
using System.Text;
using Nuvio.Application.Streams;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Tests.Streams;

public sealed class AddonSubtitleFilesTests : IDisposable
{
    private const string Srt = "1\r\n00:00:01,000 --> 00:00:04,000\r\nMerhaba dünya!\r\n";
    private static readonly AddonSubtitle Track = new("https://opensubtitles-v3.strem.io/download?secret=private", "eng");
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    public void Dispose() => root.Delete(true);

    [Theory]
    [InlineData(Srt, "srt")]
    [InlineData("\uFEFFWEBVTT\n\n00:01.000 --> 00:04.000 line:80%\nFirst cue", "vtt")]
    [InlineData("[Script Info]\nScriptType: v4.00+\n[Events]\nDialogue: 0,0:00:01.00,0:00:04.00,Default,,0,0,0,,First cue", "ass")]
    [InlineData("[Script Info]\n[V4 Styles]\n[Events]\nDialogue: Marked=0,0:00:01.00,0:00:04.00,Default,,0,0,0,,First cue", "ssa")]
    public async Task ExtensionlessFilesUseTheirContentAndStayPrivateToOnePlayer(string contents, string extension)
    {
        var handler = new Handler(_ => Content(Encoding.UTF8.GetBytes(contents)));
        using var client = new HttpClient(handler);
        await using var other = new AddonSubtitleFiles(root.FullName, client);
        var outside = await other.DownloadAsync(Track, default);
        string first;
        await using (var files = new AddonSubtitleFiles(root.FullName, client))
        {
            var paths = await Task.WhenAll(files.DownloadAsync(Track, default), files.DownloadAsync(Track, default));
            first = Assert.Single(paths.Distinct());
            Assert.Equal(2, handler.Requests.Count);
            Assert.Equal($"Subtitles 1.en.{extension}", Path.GetFileName(first));
            Assert.Equal(Encoding.UTF8.GetBytes(contents), await File.ReadAllBytesAsync(first));
            var second = await files.DownloadAsync(new("http://127.0.0.1:9000/file", "../invalid", @"..\unsafe"), default);
            Assert.Equal($"Subtitles 2.und.{extension}", Path.GetFileName(second));
            Assert.Equal(Path.GetDirectoryName(first), Path.GetDirectoryName(second));
        }
        Assert.False(Directory.Exists(Path.GetDirectoryName(first)));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public async Task FollowsBoundedCdnRedirectsAndOpensGzipWithoutAnExtension()
    {
        var handler = new Handler(uri => uri.AbsolutePath switch
        {
            "/download" => Redirect("/redirect"),
            "/redirect" => Redirect("https://subs5.strem.io/sub"),
            _ => Content(Gzip(Srt))
        });
        using var client = new HttpClient(handler);
        await using var files = new AddonSubtitleFiles(root.FullName, client);
        var file = await files.DownloadAsync(Track, default);
        Assert.Equal(Srt, await File.ReadAllTextAsync(file));
        Assert.Equal([Track.Url, "https://opensubtitles-v3.strem.io/redirect", "https://subs5.strem.io/sub"], handler.Requests);
    }

    [Theory]
    [InlineData("http://remote.test/data")]
    [InlineData("https://user:pass@cdn.test/data")]
    [InlineData("file:///C:/private")]
    [InlineData("https://cdn.test/file#private")]
    [InlineData("https://cdn.test/path|Authorization=private")]
    public async Task UnsafeAddressesAreNeverFetched(string url)
    {
        var handler = new Handler(_ => Content("unused"u8.ToArray()));
        using var client = new HttpClient(handler);
        await using var files = new AddonSubtitleFiles(root.FullName, client);
        await Assert.ThrowsAsync<StreamDiscoveryException>(() => files.DownloadAsync(new(url, "en"), default));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("http://localhost:9000/secret", 1)]
    [InlineData("https://127.0.0.1/secret", 1)]
    [InlineData("http://cdn.test/secret", 1)]
    [InlineData("https://subs5.strem.io.example.org/secret", 1)]
    [InlineData("https://user:pass@cdn.test/secret", 1)]
    [InlineData("/loop", 3)]
    public async Task StopsUnsafeOrEndlessRedirects(string destination, int expectedRequests)
    {
        var handler = new Handler(_ => Redirect(destination));
        using var client = new HttpClient(handler);
        await using var files = new AddonSubtitleFiles(root.FullName, client);
        await Assert.ThrowsAsync<StreamDiscoveryException>(() => files.DownloadAsync(Track, default));
        Assert.Equal(expectedRequests, handler.Requests.Count);
    }

    [Fact]
    public async Task RejectsInvalidMediaOversizeAndTransportFailuresWithoutCachingOrLeakingUrls()
    {
        var oversized = Srt + new string('x', 2 * 1024 * 1024);
        var replies = new Queue<byte[]>([
            [], "not a subtitle --> body"u8.ToArray(), "<html>Login required</html>"u8.ToArray(),
            "WEBVTT\n\n00:01.000 --> 00:04.000"u8.ToArray(), "[Script Info]\n[Events]\n"u8.ToArray(),
            Encoding.UTF8.GetBytes(Srt + '\0'), [0x1f, 0x8b, 0, 0xff], [0xff, 0xfe, 0x80],
            Encoding.UTF8.GetBytes(oversized), Gzip(oversized)
        ]);
        var handler = new Handler(uri => replies.Count == 0
            ? throw new HttpRequestException(uri.AbsoluteUri) : Content(replies.Dequeue()));
        using var client = new HttpClient(handler);
        await using var files = new AddonSubtitleFiles(root.FullName, client);
        var attempts = replies.Count + 1;
        for (int i = 0; i < attempts; i++)
        {
            var error = await Assert.ThrowsAsync<StreamDiscoveryException>(() => files.DownloadAsync(Track, default));
            Assert.DoesNotContain("private", error.ToString());
        }
        Assert.Equal(attempts, handler.Requests.Count);
        Assert.Empty(root.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task CallerAndSessionCancellationInterruptInFlightDownloadsAndLeaveNoFiles()
    {
        var handler = new Pending();
        using var client = new HttpClient(handler);
        await using var files = new AddonSubtitleFiles(root.FullName, client);
        using var cancellation = new CancellationTokenSource();
        var first = files.DownloadAsync(Track, cancellation.Token);
        cancellation.Cancel();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(cancellation.Token, error.CancellationToken);
        var second = files.DownloadAsync(Track, default);
        var queued = files.DownloadAsync(Track, default);
        await files.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        Assert.Empty(root.EnumerateFileSystemInfos());
    }

    private static byte[] Gzip(string value)
    {
        using var output = new MemoryStream();
        using (var zip = new GZipStream(output, CompressionMode.Compress, leaveOpen: true))
            zip.Write(Encoding.UTF8.GetBytes(value));
        return output.ToArray();
    }

    private static HttpResponseMessage Content(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
    private static HttpResponseMessage Redirect(string location) => new(HttpStatusCode.Found)
        { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    private sealed class Handler(Func<Uri, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(reply(request.RequestUri));
        }
    }

    private sealed class Pending : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        }
    }
}
