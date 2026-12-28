using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Nuvio.Application.Downloads;
using Nuvio.Application.Playback;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Downloads;
using Nuvio.Infrastructure.Playback;
using Nuvio.Media.Player;

namespace Nuvio.Tests.Downloads;

[Collection(nameof(Player.FlyleafEngineCollection))]
public sealed class DownloadTests : IAsyncLifetime
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private readonly List<DownloadQueue> queues = [];
    private const string Video = "https://fixture.invalid/stream.mp4?secret=sensitive";
    private static readonly PlaybackSession Session = new(1, "show/01", "video:01", "Sample", 1, 3) { IsCatalog = true };
    private static readonly byte[] Media = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "languages.mp4"));

    private sealed class Handler(Func<HttpRequestMessage,HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(reply(request));
    }

    private sealed class FirstPart : MemoryStream
    {
        public readonly TaskCompletionSource Reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == 0)
            {
                Media.AsMemory(0, 800).CopyTo(buffer);
                Position = 800;
                return 800;
            }
            Reading.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var queue in queues) await queue.StopAsync();
        root.Delete(true);
    }

    private DownloadQueue Open(Func<HttpRequestMessage,HttpResponseMessage> reply, int slot = 1)
    {
        // Reversible test envelope. Production supplies DPAPI.
        var queue = TransferServices.Create(root.FullName, slot,
            source => Encoding.ASCII.GetBytes(Convert.ToBase64String(source)),
            source => Convert.FromBase64String(Encoding.ASCII.GetString(source)), new Handler(reply));
        queues.Add(queue);
        return queue;
    }

    private static HttpResponseMessage Start(FirstPart part)
    {
        var message = new HttpResponseMessage { Content = new StreamContent(part) };
        message.Headers.ETag = new("\"v1\"");
        message.Content.Headers.ContentLength = Media.Length;
        return message;
    }

    private static async Task<Download> WaitAsync(DownloadQueue queue, DownloadStatus status)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var item = Assert.Single(await queue.ListAsync(deadline.Token));
            if (item.Status == status) return item;
            if (item.Status == DownloadStatus.Failed) Assert.Fail(item.Error);
            await Task.Delay(20, deadline.Token);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PersistedRangeResumesWithValidatorAndOriginalHistory(bool pause)
    {
        using var part = new FirstPart();
        var queue = Open(_ => Start(part));
        var id = await queue.EnqueueAsync(new(Session, Video));
        await part.Reading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        if (pause) await queue.PauseAsync(id);
        await Task.WhenAll(queue.StopAsync(), queue.StopAsync());
        var bytes = await File.ReadAllBytesAsync(Path.Combine(root.FullName, "downloads-1", "queue.bin"));
        Assert.DoesNotContain("sensitive", Encoding.UTF8.GetString(bytes));

        HttpRequestHeaders? headers = null;
        var resumed = Open(request =>
        {
            headers = request.Headers;
            var message = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(Media[800..])
            };
            message.Content.Headers.ContentRange = new(800, Media.Length - 1, Media.Length);
            return message;
        });
        Assert.Equal(800, (await WaitAsync(resumed, DownloadStatus.Paused)).Bytes);
        await resumed.ResumeAsync();
        Assert.Equal(Media.Length, (await WaitAsync(resumed, DownloadStatus.Completed)).Bytes);
        Assert.Equal("bytes=800-", headers?.Range?.ToString());
        Assert.Equal("\"v1\"", headers?.IfRange?.ToString());
        Assert.Equal(Media, await File.ReadAllBytesAsync(Directory.GetFiles(root.FullName,"*.mp4",SearchOption.AllDirectories).Single()));
        Assert.Equal(Session, (await resumed.PlaybackAsync(id)).Session);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(206)]
    [InlineData(416)]
    public async Task StaleRangeIsNeverSpliced(int status)
    {
        using var part = new FirstPart();
        int attempts = 0;
        var queue = Open(request =>
        {
            if (attempts++ == 0) return Start(part);
            if (request.Headers.Range == null || status == 200) return new() { Content = new ByteArrayContent(Media) };
            var message = new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent(new byte[4]) };
            message.Content.Headers.ContentRange = new(42,45,100);
            return message;
        });
        var id = await queue.EnqueueAsync(new(Session, Video));
        await part.Reading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await queue.PauseAsync(id);
        await queue.ResumeAsync(id);
        await WaitAsync(queue, DownloadStatus.Completed);
        Assert.Equal(status == 200 ? 2 : 3, attempts);
        Assert.Equal(Media, await File.ReadAllBytesAsync(Directory.GetFiles(root.FullName,"*.mp4",SearchOption.AllDirectories).Single()));
    }

    [Fact]
    public async Task DeletionDrainsWriterAndCleansOnlyThisSlot()
    {
        using var part = new FirstPart();
        var queue = Open(_ => Start(part));
        var id = await queue.EnqueueAsync(new(Session, Video));
        await part.Reading.Task.WaitAsync(TimeSpan.FromSeconds(4));
        var other = Open(_ => throw new InvalidOperationException(), 2);
        Assert.Empty(await other.ListAsync());
        await Assert.ThrowsAsync<DownloadException>(() => other.EnqueueAsync(new(Session, Video)));
        await Assert.ThrowsAsync<DownloadException>(() => queue.EnqueueAsync(new(Session, Video)));
        var competing = Open(_ => throw new InvalidOperationException());
        await Assert.ThrowsAsync<DownloadException>(() => competing.ListAsync());
        await queue.DeleteAsync(id);
        await queue.StopAsync();
        Assert.Empty(await competing.ListAsync());
        Assert.Empty(Directory.GetFiles(root.FullName, "*.mp4", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task FolderIsChosenByTheCurrentProfileAndUnavailableAfterClose()
    {
        var queue = Open(_ => throw new InvalidOperationException(), 2);
        string? directory = null;
        await queue.OpenFolderAsync(path => directory = path);
        Assert.Equal(Path.Combine(root.FullName, "downloads-2"), directory);
        Assert.True(Directory.Exists(directory));
        await queue.StopAsync();
        await Assert.ThrowsAsync<DownloadException>(() => queue.OpenFolderAsync(_ => Assert.Fail()));
    }

    [Fact]
    public async Task ProfileCloseInterruptsPendingCaptionBeforeReleasingTheQueue()
    {
        var handler = new PendingCaption();
        var queue = TransferServices.Create(root.FullName, 1, bytes => bytes.ToArray(), bytes => bytes.ToArray(), handler);
        queues.Add(queue);
        var id = await queue.EnqueueAsync(new(Session, Video));
        await WaitAsync(queue, DownloadStatus.Completed);
        var saving = queue.SaveCaptionAsync(id, "https://fixture.invalid/preview.srt", "en");
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await queue.StopAsync().WaitAsync(TimeSpan.FromSeconds(4));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saving);
        Assert.Empty(Directory.GetFiles(root.FullName, "*.srt", SearchOption.AllDirectories));
    }

    private sealed class PendingCaption : HttpMessageHandler
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(".srt"))
            {
                Started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
            return new() { Content = new ByteArrayContent(Media) };
        }
    }

    [Fact]
    public async Task OfflinePlaybackRendersSelectedCaptionAfterClosingNetwork()
    {
        var online = Open(request => new()
        {
            Content = request.RequestUri!.AbsolutePath.EndsWith(".srt", StringComparison.Ordinal)
                ? new StringContent("1\n00:00:00,000 --> 00:00:03,950\nOFFLINE CAPTIONS\n\n")
                : new ByteArrayContent(Media)
        });
        var id = await online.EnqueueAsync(new(Session, Video));
        await WaitAsync(online, DownloadStatus.Completed);
        await online.SaveCaptionAsync(id, "https://fixture.invalid/track.srt", "en");
        await online.StopAsync();
        var offline = Open(_ => throw new InvalidOperationException());
        var request = await offline.PlaybackAsync(id);
        var progress = new PlaybackProgressService(new JsonPlaybackProgressStore(root.FullName), TimeProvider.System);
        var coordinator = new PlaybackCoordinator(progress, new FlyleafPlayerFactory(new("default","en", useForcedSubtitles: false)));
        try
        {
            var player = await coordinator.OpenAsync(request);
            var pixels = new byte[player.Width * player.Height * 4];
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < TimeSpan.FromSeconds(6))
            {
                Assert.Null(player.Snapshot.Error);
                if (player.Snapshot.IsReady && player.TryCopyFrame(pixels) && HasWhiteText(pixels)) return;
                await Task.Delay(20);
            }
            Assert.Fail("No white text on the black fixture.");
        }
        finally
        {
            await coordinator.CloseAsync();
            await offline.DeleteAsync(id);
            Assert.Empty(Directory.GetFiles(root.FullName, "*.srt", SearchOption.AllDirectories));
        }
    }

    private static bool HasWhiteText(byte[] pixels)
    {
        var count = 0;
        for (int i = pixels.Length / 2; i < pixels.Length; i += 4)
            if (pixels[i] > 190 && pixels[i+1] > 190 && pixels[i+2] > 190 && ++count >= 100) return true;
        return false;
    }

    [Theory]
    [InlineData("https://user@fixture.invalid/video")]
    [InlineData("http://insecure.invalid/movie")]
    [InlineData("https://fixture.invalid/hls.m3u8?token=secret")]
    [InlineData("https://fixture.invalid/playlist.MPD?filename=movie.mp4")]
    [InlineData("https://fixture.invalid/video.ism")]
    [InlineData("https://fixture.invalid/movie.m3u")]
    [InlineData("file:///C:/movie.mp4")]
    public async Task RejectsUnsupportedSourcesBeforeQueuing(string url)
    {
        var queue = Open(_ => throw new InvalidOperationException());
        await Assert.ThrowsAsync<DownloadException>(() => queue.EnqueueAsync(new(Session, url)));
        Assert.Empty(await queue.ListAsync());
    }

    [Fact]
    public async Task SourceErrorsHideProviderCredentials()
    {
        var queue = Open(_ => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(Video) } });
        await queue.EnqueueAsync(new(Session, Video));
        var failure = await WaitAsync(queue, DownloadStatus.Failed);
        Assert.DoesNotContain("sensitive", failure.Error!);
    }
}
