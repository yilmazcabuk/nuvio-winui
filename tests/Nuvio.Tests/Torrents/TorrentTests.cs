using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using MonoTorrent;
using MonoTorrent.Client;
using Nuvio.Application.Downloads;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Torrents;
using Nuvio.Infrastructure.Torrents;

namespace Nuvio.Tests.Torrents;

public sealed class TorrentTests
{
    [Theory]
    [InlineData(null,null,2)]
    [InlineData(1,null,1)]
    [InlineData(0,null,-1)]
    [InlineData(4,null,-1)]
    [InlineData(null,"S02E03.mkv",1)]
    [InlineData(null,"missing.mkv",-1)]
    public void SelectsOnlyTheRequestedVideo(int? index,string? name,int expected)
    {
        var source = new TorrentSource("fixture", index, name);
        Assert.Equal(expected, source.Select([new("readme.txt",9999),new("s02e03.mkv",2),new("movie.mp4",40)]));
    }

    private sealed class Metadata(byte[] data) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(data) });
    }

    private sealed class Pending : HttpMessageHandler
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public async Task CancellingPendingMetadataShutsDownTheEngine()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var handler = new Pending();
            using var engine = new TorrentEngine(root.FullName, handler);
            using var cancellation = new CancellationTokenSource();
            var opening = engine.OpenAsync(new("https://fixture.invalid/video.torrent"), cancellation.Token);
            await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Empty(root.EnumerateDirectories());
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task LoopbackPeerTransfersVerifiedFixtureAndServesSeeksUntilClosed()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = timeout.Token;
        var root = Directory.CreateTempSubdirectory();
        var seed = root.CreateSubdirectory("seed");
        var path = Path.Combine(seed.FullName,"clip.mp4");
        var fixture = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory,"Fixtures","resume.mp4"),ct);
        await File.WriteAllBytesAsync(path,fixture,ct);
        var torrent = await new TorrentCreator(TorrentType.V1Only).CreateAsync(new TorrentFileSource(path),ct);
        using var port = new TcpListener(IPAddress.Loopback,0);
        port.Start();
        var endpoint = (IPEndPoint)port.LocalEndpoint;
        port.Stop();
        using var seeder = new ClientEngine(new EngineSettingsBuilder
        {
            AllowPortForwarding = false, AllowLocalPeerDiscovery = false, DhtEndPoint = null,
            AutoSaveLoadFastResume = false, AutoSaveLoadDhtCache = false, AutoSaveLoadMagnetLinkMetadata = false,
            ListenEndPoints = new() { ["ipv4"] = endpoint }, CacheDirectory = Path.Combine(root.FullName,"metadata")
        }.ToSettings());
        try
        {
            var manager = await seeder.AddAsync(Torrent.Load(torrent), seed.FullName,
                new TorrentSettingsBuilder { AllowDht = false, AllowPeerExchange = false }.ToSettings());
            await manager.StartAsync();
            while (manager.State != TorrentState.Seeding) await Task.Delay(50,ct);
            using var client = new TorrentEngine(root.FullName, new Metadata(torrent.Encode()));
            var source = new TorrentSource("https://fixture.invalid/clip.torrent", LoopbackPeer: endpoint.Port);
            var movie = new Download(Guid.NewGuid(), new PlaybackSession(1,"test","test","Controlled file"), DownloadKind.Torrent);
            var downloaded = await client.TransferAsync(new(movie,client.Encode(source)),
                _ => Task.CompletedTask, ct);
            Assert.Equal(fixture.Length,downloaded);
            Assert.Equal(fixture, await File.ReadAllBytesAsync(Path.Combine(root.FullName,$"{movie.Id:N}.mp4"),ct));
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
            var stream = await client.OpenAsync(source,ct);
            var url = new Uri(stream.LocalUrl);
            await using (stream)
            {
                Assert.Equal("127.0.0.1",url.Host);
                foreach (var start in new[]{fixture.Length - 250,300})
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get,url);
                    request.Headers.Range = new RangeHeaderValue(start,start+127);
                    using var response = await http.SendAsync(request,ct);
                    Assert.Equal(HttpStatusCode.PartialContent,response.StatusCode);
                    Assert.Equal(fixture[start..(start+128)],await response.Content.ReadAsByteArrayAsync(ct));
                }
            }
            await Assert.ThrowsAnyAsync<HttpRequestException>(() => http.GetAsync(url,ct));
            Assert.Empty(root.EnumerateDirectories("pieces-*"));
        }
        finally
        {
            await seeder.StopAllAsync(TimeSpan.FromSeconds(1));
            root.Delete(true);
        }
    }
}
