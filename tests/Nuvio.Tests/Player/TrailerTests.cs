using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Application.Trailers;

namespace Nuvio.Tests.Player;

public sealed class TrailerTests
{
    [Fact]
    public void FirstFrameIsImmediateAndEquivalentTargetsReuseBuffers()
    {
        Assert.Null(TrailerFrameSize.Update(null, 1, 1, 0));
        var initial = Assert.IsType<TrailerFrameSize>(TrailerFrameSize.Update(null, 3840, 2160, 0));
        Assert.Equal((1920, 1080), (initial.Width, initial.Height));
        Assert.Equal(TimeSpan.Zero, initial.Delay(false, 0));
        Assert.Same(initial, TrailerFrameSize.Update(initial, 2560, 1440, 10));
        Assert.Same(initial, TrailerFrameSize.Update(initial, 0, 0, 20));
    }

    [Fact]
    public void OnlyNewTargetsRestartTheResizeDelay()
    {
        var first = TrailerFrameSize.Update(null, 1024, 640, 0);
        var next = Assert.IsType<TrailerFrameSize>(TrailerFrameSize.Update(first, 1100, 640, 100));
        Assert.Equal(TimeSpan.FromMilliseconds(100), next.Delay(true, 120));
        Assert.Same(next, TrailerFrameSize.Update(next, 1100, 640, 200));
        Assert.Equal(TimeSpan.Zero, next.Delay(true, 220));
    }

    [Fact]
    public async Task FullPlaybackCancelsQueuedPreviewWhilePreviousClipReleases()
    {
        var factory = new Factory();
        var trailers = new TrailerPlayback(factory);
        var hover = Assert.IsType<Preview>(await trailers.OpenAsync(new("hover", null), default));
        hover.SetPaused(true);
        Assert.True(hover.Snapshot.IsPaused);
        var opening = trailers.OpenAsync(new("details", null), default);
        var playback = trailers.StopAsync();
        Assert.False(playback.IsCompleted);
        hover.Release.SetResult();
        await playback;
        Assert.Null(await opening);
        await trailers.StopAsync();
        Assert.Equal(1, hover.Disposals);
        Assert.Equal(1, factory.Opens);
    }

    private sealed class Factory : IVideoPlayerFactory
    {
        public int Opens { get; private set; }
        public IVideoPlayer Create(string source, TimeSpan start, string? language)
        {
            Opens++;
            return new Preview();
        }
    }

    private sealed class Preview : IVideoPlayer
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Disposals { get; private set; }
        public int Width => 2;
        public int Height => 2;
        public PlaybackSnapshot Snapshot { get; private set; }
        public bool TryCopyFrame(Span<byte> destination) => false;
        public void SetPaused(bool value) => Snapshot = Snapshot with { IsPaused = value };
        public void Seek(TimeSpan position) => throw new NotSupportedException();
        public void SetVolume(double volume) => throw new NotSupportedException();
        public void Dispose() => Disposals++;
        public async ValueTask DisposeAsync()
        {
            await Release.Task;
            Dispose();
        }
    }
}
