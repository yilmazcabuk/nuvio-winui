using System.Diagnostics;
using Nuvio.Application.Player;
using Nuvio.Media.Player;

namespace Nuvio.Tests.Player;

public sealed class FlyleafPlayerTests
{
    private static readonly string Clip = Path.Combine(AppContext.BaseDirectory, "Fixtures", "video.mp4");

    [Fact]
    public async Task PlaysTheBundledClipWithOpaqueFramesAndTransportControls()
    {
        await using IVideoPlayer player = new FlyleafPlayer(Clip, 320, 180, paused: true, volume: 0);
        var pixels = new byte[player.Width * player.Height * 4];
        await WaitFor(player, state => state.IsReady && state.IsPaused &&
            state.Duration > TimeSpan.FromSeconds(2) && player.TryCopyFrame(pixels));
        for (int i = 3; i < pixels.Length; i += 4)
            Assert.Equal(255, pixels[i]);

        player.SetVolume(42);
        player.Seek(TimeSpan.FromSeconds(2));
        await WaitFor(player, state => state.IsPaused && state.Volume == 42 &&
            Math.Abs(state.Position.TotalSeconds - 2) < 0.15);
        player.SetVolume(0);
        player.SetPaused(false);
        await WaitFor(player, state => !state.IsPaused && state.Position.TotalSeconds > 2.2 &&
            player.TryCopyFrame(pixels));
        player.SetPaused(true);
        await WaitFor(player, state => state.IsPaused);
    }

    [Fact]
    public async Task RestoresPositionThenSeeksToTheEndOfTheFile()
    {
        await using var player = new FlyleafPlayer(Clip, 160, 90, TimeSpan.FromSeconds(1), paused: true, volume: 0);
        await WaitFor(player, state => state.IsReady && state.Duration.TotalSeconds > 2 &&
            Math.Abs(state.Position.TotalSeconds - 1) < 0.15);
        player.SetPaused(false);
        await WaitFor(player, state => !state.IsPaused && state.Position.TotalSeconds > 1.1);
        player.Seek(player.Snapshot.Duration - TimeSpan.FromMilliseconds(300));
        await WaitFor(player, state => state.IsEnded);
        player.SetPaused(false);
        await WaitFor(player, state => !state.IsEnded && !state.IsPaused && state.Position < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task RendersKnownColorsAndRetainsTheLatestSeekWhileOpening()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4");
        await using var player = new FlyleafPlayer(source, 160, 90, paused: true);
        var pixels = new byte[160 * 90 * 4];
        player.Seek(TimeSpan.FromSeconds(1));
        player.Seek(TimeSpan.FromSeconds(5));
        await WaitFor(player, state => state.IsReady && state.IsPaused &&
            state.Position.TotalSeconds >= 4.9 && player.TryCopyFrame(pixels));
        // Bundled #2255aa fixture in BGRA order, allowing for YUV conversion.
        Assert.InRange(pixels[0], 165, 175);
        Assert.InRange(pixels[1], 80, 90);
        Assert.InRange(pixels[2], 28, 40);
        Assert.Equal(255, pixels[3]);
    }

    [Fact]
    public async Task MissingSourceProducesAnErrorWithoutMarkingPlaybackComplete()
    {
        await using var player = new FlyleafPlayer(Clip + ".missing", 160, 90);
        await WaitFor(player, state => !string.IsNullOrEmpty(state.Error));
        Assert.False(player.Snapshot.IsEnded);
        Assert.False(player.Snapshot.IsReady);
    }

    [Fact]
    public async Task CanCloseWhileOpeningWithoutFurtherFramesOrCallbacks()
    {
        using var player = new FlyleafPlayer(Clip, 160, 90, volume: 0);
        await player.DisposeAsync();
        await player.DisposeAsync();
        Assert.False(player.TryCopyFrame(new byte[160 * 90 * 4]));
        Assert.Null(player.Snapshot.Error);
    }

    private static async Task WaitFor(IVideoPlayer player, Func<PlaybackSnapshot, bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            var state = player.Snapshot;
            if (predicate(state)) return;
            Assert.Null(state.Error);
            Assert.True(timer.Elapsed.TotalSeconds < 8, $"Timed out during playback. Last snapshot: {state}");
            await Task.Delay(20);
        }
    }
}
