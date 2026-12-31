using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Application.Streams;
using Nuvio.Domain.Streams;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Streams;
using Nuvio.Media.Player;

namespace Nuvio.Tests.Player;

[Collection(nameof(FlyleafEngineCollection))]
public sealed class StreamPlaybackJourneyTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-stream-journey-");

    [Fact]
    public async Task ASeekBurstReportsOnlyConfirmedPositionsAndSettlesOnTheLastDestination()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var clip = Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4");
        await using var player = new FlyleafPlayer(clip, 320, 180, paused: true, volume: 0);
        await WaitForFrameAsync(player, 0, timeout.Token);
        foreach (var second in new[] { 10, 138, 13, 144, 44, 130, 29 })
        {
            player.Seek(TimeSpan.FromSeconds(second));
            var state = player.Snapshot;
            if (state.IsSeeking)
            {
                Assert.True(state.IsBuffering);
                Assert.False(state.CanReportProgress);
                Assert.NotEqual(TimeSpan.FromSeconds(second), state.Position);
            }
            await Task.Delay(3, timeout.Token);
        }
        await WaitForFrameAsync(player, 29, timeout.Token, requireSeek: true);
        var result = player.Snapshot;
        Assert.True(result.CanReportProgress);
        Assert.Equal(TimeSpan.FromSeconds(29), result.LastSeek?.Target);
        Assert.True(result.LastSeek?.Succeeded);
    }

    [Fact]
    public async Task FlyleafRestoresAPausedMutedReplacementAfterTheCompletionThreshold()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var clip = Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4");
        var episode = new Nuvio.Domain.Playback.PlaybackSession(1, "series", "source-a", "Pilot", 1, 1) { IsCatalog = true };
        var progress = new PlaybackProgressService(new JsonPlaybackProgressStore(root.FullName), TimeProvider.System);
        var first = new PlaybackCoordinator(progress, new PausedPlayerFactory());
        PlaybackTransition transition;
        try
        {
            var player = await first.OpenAsync(new(episode, clip), timeout.Token);
            await WaitForFrameAsync(player, 0, timeout.Token);
            player.Seek(TimeSpan.FromSeconds(140));
            await WaitForFrameAsync(player, 140, timeout.Token, requireSeek: true);
            transition = Assert.IsType<PlaybackTransition>(first.CaptureTransition(37));
        }
        finally { await first.CloseAsync(); }
        Assert.Equal(0, await progress.ResumeAsync(episode, 0, timeout.Token));
        var second = new PlaybackCoordinator(progress, new FlyleafPlayerFactory());
        try
        {
            var request = new PlaybackRequest(episode with { VideoId = "source-b" }, clip);
            var replacement = await second.OpenAsync(request.Continuing(transition), timeout.Token);
            Assert.Equal(0, replacement.Snapshot.Volume);
            await WaitForFrameAsync(replacement, 140, timeout.Token);
            Assert.True(replacement.Snapshot.IsPaused);
            Assert.Equal(0, replacement.Snapshot.Volume);
        }
        finally { await second.CloseAsync(); }
        Assert.Equal(1, Assert.Single(await progress.ListAsync(1, timeout.Token)).Watched?.PlayCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIgnoredResumePreservesTheCheckpointButAnExplicitRewindReplacesIt(bool rangeSupport)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = timeout.Token;
        var video = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4"), ct);
        await using var addon = new LoopbackAddon(video, ct, rangeSupport);
        using var provider = new AddonStreamProvider(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false, UseDefaultCredentials = false
        });
        var discovery = new StreamDiscoveryService(provider);
        var title = Assert.Single(await discovery.CatalogAsync(addon.Address, ct));
        var episode = Assert.Single(await discovery.EpisodesAsync(addon.Address, title.ContentId, ct));
        var option = Assert.Single(await discovery.StreamsAsync(addon.Address, title.ContentType, episode.VideoId, ct));
        var (library, playback) = OpenProfile();
        var request = library.CatalogPlayback(title, option, episode);
        var progress = new PlaybackProgressService(new JsonPlaybackProgressStore(root.FullName), TimeProvider.System);
        await progress.RecordAsync(request.Session, 35_000, 150_000, cancellationToken: ct);
        var path = Path.Combine(root.FullName, "playback-1.json");
        var before = await File.ReadAllBytesAsync(path, ct);
        try
        {
            var player = await playback.OpenAsync(request, ct);
            await WaitForFrameAsync(player, rangeSupport ? 35 : 0, ct);
            Assert.Equal(rangeSupport, player.Snapshot.CanSeek);
            Assert.False(player.Snapshot.HasUserSeek);
            if (rangeSupport)
            {
                player.Seek(TimeSpan.FromSeconds(12));
                // Flyleaf can present the destination frame before the seek completion callback.
                // Both signals must arrive before testing whether the coordinator accepts a rewind.
                await WaitForFrameAsync(player, 12, ct, requireSeek: true);
                Assert.True(player.Snapshot.HasUserSeek);
                Assert.True(await playback.CheckpointAsync());
            }
            else
            {
                player.Seek(TimeSpan.FromSeconds(40));
                player.SetPaused(false);
                while (player.Snapshot.Position < TimeSpan.FromSeconds(2)) await Task.Delay(20, ct);
                Assert.True(player.Snapshot.Position < TimeSpan.FromSeconds(35));
                Assert.Null(player.Snapshot.LastSeek);
                Assert.False(await playback.CheckpointAsync());
            }
        }
        finally { await playback.CloseAsync(exitingApp: true); }

        if (!rangeSupport) Assert.Equal(before, await File.ReadAllBytesAsync(path, ct));
        await AssertHistoryAsync(rangeSupport ? 12_000 : 35_000, episode.VideoId, ct);
    }

    [Fact]
    public async Task RestartResumesTheSameEpisodeAfterTheProviderChangesIdsAndStreamUrls()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = timeout.Token;
        var video = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4"), ct);
        await using var addon = new LoopbackAddon(video, ct);
        using var provider = new AddonStreamProvider(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false, UseDefaultCredentials = false
        });
        var discovery = new StreamDiscoveryService(provider);
        var title = Assert.Single(await discovery.CatalogAsync(addon.Address, ct));
        var episode = Assert.Single(await discovery.EpisodesAsync(addon.Address, title.ContentId, ct));
        var first = Assert.Single(await discovery.StreamsAsync(addon.Address, title.ContentType, episode.VideoId, ct));
        var (library, playback) = OpenProfile();
        try
        {
            var player = await playback.OpenAsync(library.CatalogPlayback(title, first, episode), ct);
            await WaitForFrameAsync(player, 0, ct);
            player.Seek(TimeSpan.FromSeconds(62));
            await WaitForFrameAsync(player, 62, ct);
            await playback.CheckpointAsync();
            await AssertHistoryAsync(62_000, "opaque:episode:abc", ct);
        }
        finally { await playback.CloseAsync(); }

        var (restarted, resumed) = OpenProfile();
        try
        {
            var card = Assert.Single(LibraryQuery.ContinueWatching(await restarted.LoadAsync([title], ct)));
            var saved = card.Progress!.Session;
            var episodes = await discovery.EpisodesAsync(addon.Address, card.Title.ContentId, ct);
            var resume = new Episode(saved.VideoId, saved.SeasonNumber!.Value, saved.EpisodeNumber!.Value, "");
            var selected = resume.ResolveForResume(episodes);
            Assert.NotNull(selected);
            Assert.NotEqual(saved.VideoId, selected.VideoId);
            var next = Assert.Single(await discovery.StreamsAsync(addon.Address, card.Title.ContentType, selected.VideoId, ct));
            Assert.NotEqual(first.Url, next.Url);
            var player = await resumed.OpenAsync(restarted.CatalogPlayback(card.Title, next, selected), ct);
            await WaitForFrameAsync(player, 62, ct);
            player.Seek(TimeSpan.FromSeconds(85));
            await WaitForFrameAsync(player, 85, ct);
            await resumed.CheckpointAsync();
            await AssertHistoryAsync(85_000, "opaque:episode:def", ct);
            player.Seek(TimeSpan.FromSeconds(140));
            await WaitForFrameAsync(player, 140, ct);
            await resumed.CheckpointAsync();
        }
        finally { await resumed.CloseAsync(); }

        await AssertHistoryAsync(150_000, "opaque:episode:def", ct, completed: true);
    }

    private (BrowseLibrary, PlaybackCoordinator) OpenProfile()
    {
        var files = new LocalLibraryService(new JsonLocalLibraryStore(root.FullName));
        var progress = new PlaybackProgressService(new JsonPlaybackProgressStore(root.FullName), TimeProvider.System);
        return (new BrowseLibrary(files, progress, 1), new PlaybackCoordinator(progress, new PausedPlayerFactory()));
    }

    private sealed class PausedPlayerFactory : IVideoPlayerFactory
    {
        public IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage) =>
            new FlyleafPlayer(source, 320, 180, start, paused: true, volume: 0);
    }

    private static async Task WaitForFrameAsync(IVideoPlayer player, int seconds, CancellationToken ct,
        bool requireSeek = false)
    {
        var pixels = new byte[player.Width * player.Height * 4];
        while (true)
        {
            var state = player.Snapshot;
            Assert.Null(state.Error);
            if (state.IsReady && state.IsPaused && (!requireSeek || state.HasUserSeek) && state.Duration.TotalSeconds >= 149 &&
                Math.Abs(state.Position.TotalSeconds - seconds) < 0.5 && player.TryCopyFrame(pixels)) return;
            await Task.Delay(20, ct);
        }
    }

    private async Task AssertHistoryAsync(long positionMs, string videoId, CancellationToken ct, bool completed = false)
    {
        var saved = Assert.Single(await new JsonPlaybackProgressStore(root.FullName).ReadAsync(1, ct));
        Assert.Equal("show_s2e7", saved.ProgressKey);
        Assert.True(saved.Session.IsCatalog);
        Assert.Equal("show", saved.Session.ParentMetaId);
        Assert.Equal(videoId, saved.Session.VideoId);
        Assert.Equal(2, saved.Session.SeasonNumber);
        Assert.Equal(7, saved.Session.EpisodeNumber);
        Assert.InRange(saved.LastPositionMs, positionMs - 500, positionMs + 500);
        Assert.Equal(completed, saved.IsCompleted);
        if (completed) Assert.Equal(1, saved.Watched?.PlayCount);
        else Assert.Null(saved.Watched);
        var json = await File.ReadAllTextAsync(Path.Combine(root.FullName, "playback-1.json"), ct);
        Assert.DoesNotContain("127.0.0.1", json);
        Assert.DoesNotContain("clip.mp4", json);
        Assert.DoesNotContain("revision=", json);
    }

    public void Dispose() => root.Delete(recursive: true);

    // Each lookup invalidates the previous video address. A stale player URL receives a 404.
    private sealed class LoopbackAddon : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop;
        private readonly Task serving;
        private readonly bool rangeSupport;
        private int revision;
        private string ClipPath => $"/clip.mp4?revision={revision}";
        public string Address { get; }

        public LoopbackAddon(byte[] video, CancellationToken ct, bool rangeSupport = true)
        {
            this.rangeSupport = rangeSupport;
            listener.Start();
            Address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            serving = ServeAsync(video, stop.Token);
        }

        private async Task ServeAsync(byte[] video, CancellationToken ct)
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync(ct);
                    try { await RespondAsync(client.GetStream(), video, ct); }
                    catch (IOException) { /* A seek may abandon an in-flight range. */ }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        }

        private async Task RespondAsync(NetworkStream stream, byte[] video, CancellationToken ct)
        {
            using var reader = new StreamReader(stream, Encoding.ASCII, false, leaveOpen: true);
            var request = (await reader.ReadLineAsync(ct))?.Split(' ');
            if (request is not ["GET" or "HEAD", var target, _]) return;
            string? range = null;
            while (await reader.ReadLineAsync(ct) is { Length: > 0 } header)
                if (header.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)) range = header[6..].Trim();

            var path = Uri.UnescapeDataString(target);
            var lookup = revision == 0 ? "/stream/series/opaque:episode:abc.json" : "/stream/series/opaque:episode:def.json";
            if (path == lookup) revision++;
            var json = path switch
            {
                "/manifest.json" => """{"catalogs":[{"type":"series","id":"shows"}]}""",
                "/catalog/series/shows.json" => """{"metas":[{"id":"show","type":"series","name":"Example"}]}""",
                "/meta/series/show.json" when revision == 0 =>
                    """{"meta":{"videos":[{"id":"opaque:episode:abc","season":2,"episode":7,"title":"Seven"}]}}""",
                "/meta/series/show.json" =>
                    """{"meta":{"videos":[{"id":"opaque:episode:abc","season":1,"episode":1,"title":"One"},{"id":"opaque:episode:def","season":2,"episode":7,"title":"Seven"}]}}""",
                _ when path == lookup =>
                    $$$"""{"streams":[{"url":"{{{Address}}}{{{ClipPath}}}"}]}""",
                _ => null
            };
            var status = "200 OK";
            var headers = "Content-Type: application/json\r\n";
            ReadOnlyMemory<byte> body = default;
            if (json is not null) body = Encoding.UTF8.GetBytes(json);
            else if (path == ClipPath && revision > 0)
            {
                headers = "Content-Type: video/mp4\r\n" + (rangeSupport ? "Accept-Ranges: bytes\r\n" : "");
                if (range is null || !rangeSupport) body = video;
                else if (TryGetRange(range, video.Length, out var start, out var end))
                {
                    status = "206 Partial Content";
                    headers += $"Content-Range: bytes {start}-{end}/{video.Length}\r\n";
                    body = video.AsMemory(start, end - start + 1);
                }
                else
                {
                    status = "416 Range Not Satisfiable";
                    headers += $"Content-Range: bytes */{video.Length}\r\n";
                }
            }
            else status = "404 Not Found";

            var response = $"HTTP/1.1 {status}\r\n{headers}Content-Length: {body.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(response), ct);
            if (request[0] == "GET") await stream.WriteAsync(body, ct);
        }

        private static bool TryGetRange(string value, int length, out int start, out int end)
        {
            start = 0;
            end = length - 1;
            if (!RangeHeaderValue.TryParse(value, out var header) || header.Unit != "bytes" ||
                header.Ranges.Count != 1) return false;
            var range = header.Ranges.Single();
            if (range.From >= length) return false;
            start = (int)(range.From ?? Math.Max(0, length - range.To!.Value));
            if (range.From.HasValue && range.To.HasValue) end = (int)Math.Min(end, range.To.Value);
            return start <= end;
        }

        public async ValueTask DisposeAsync()
        {
            stop.Cancel();
            try { await serving; }
            finally { listener.Stop(); stop.Dispose(); }
        }
    }
}
