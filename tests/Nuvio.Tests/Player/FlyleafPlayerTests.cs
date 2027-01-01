using System.Diagnostics;
using Nuvio.Application.Player;
using Nuvio.Media.Player;

namespace Nuvio.Tests.Player;

[Collection(nameof(FlyleafEngineCollection))]
public sealed class FlyleafPlayerTests
{
    private static readonly string Clip = Path.Combine(AppContext.BaseDirectory, "Fixtures", "video.mp4");

    [Fact]
    public async Task AmbientLightUsesTheVideoViewportAndLeavesTheRetainedFrameAvailable()
    {
        var source = Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4");
        await using var player = new FlyleafPlayer(source, 320, 180, paused: true, volume: 0);
        await WaitFor(player, s => s.IsReady && s.IsPaused);
        player.Resize(320, 320, 1, 1, false);
        await WaitFor(player, _ => player.PollAmbient().HasValue);
        var light = player.PollAmbient()!.Value;
        Assert.False(light.Vertical);
        Assert.InRange(light.Fraction, .21, .22);
        foreach (var edge in new[] { light.First, light.Last })
        foreach (var rgb in new[] { edge.Start, edge.Middle, edge.End })
        {
            Assert.InRange(rgb >> 16, 28, 40);
            Assert.InRange((rgb >> 8) & 255, 80, 90);
            Assert.InRange(rgb & 255, 165, 175);
        }
        Assert.True(player.TryCopyFrame(new byte[320 * 180 * 4]));
        player.Resize(640, 180, 1, 1, false);
        Assert.Null(player.PollAmbient());
        await WaitFor(player, _ => player.PollAmbient() is { Vertical: true, Fraction: > .24 and < .25 });
        player.Resize(640, 180, 1, 1, true);
        Assert.Null(player.PollAmbient());
        await player.DisposeAsync();
        Assert.Null(player.PollAmbient());
    }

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
        await WaitFor(player, state => state.IsReady && state.IsPaused && state.LastSeek is { Succeeded: true } &&
            state.Position.TotalSeconds >= 4.9 && player.TryCopyFrame(pixels));
        Assert.True(player.Snapshot.HasUserSeek);
        Assert.True(player.Snapshot.CanSeek);
        var result = Assert.IsType<SeekResult>(player.Snapshot.LastSeek);
        Assert.True(result.Succeeded);
        Assert.Equal(TimeSpan.FromSeconds(5), result.Target);
        // Bundled #2255aa fixture in BGRA order, allowing for YUV conversion.
        Assert.InRange(pixels[0], 165, 175);
        Assert.InRange(pixels[1], 80, 90);
        Assert.InRange(pixels[2], 28, 40);
        Assert.Equal(255, pixels[3]);
        Assert.False(player.TryCopyFrame(pixels));
        // A new seek to the same timestamp supplies a fresh frame despite an unchanged clock.
        player.Seek(TimeSpan.FromSeconds(5));
        await WaitFor(player, state => state.IsPaused && state.LastSeek?.Sequence > result.Sequence && player.TryCopyFrame(pixels));
        Assert.Equal(result with { Sequence = result.Sequence + 1 }, player.Snapshot.LastSeek);
        Assert.InRange(pixels[0], 165, 175);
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

    [Fact]
    public async Task WinUiCaptionsRemainIndependentThroughRetimingAndTrackChanges()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var main = Path.Combine(folder.FullName, "main.en.srt");
            var translation = Path.Combine(folder.FullName, "extra.fr.srt");
            await File.WriteAllTextAsync(main, "1\n00:00:00,000 --> 00:00:08,000\nHello\n\n");
            await File.WriteAllTextAsync(translation, "1\n00:00:00,000 --> 00:00:08,000\nBonjour\n\n");
            await using var player = new FlyleafPlayer(Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4"),
                320, 180, volume: 0, textCaptions: true);
            await WaitFor(player, s => s.IsReady);
            player.LoadSubtitle(main);
            player.LoadSubtitle(translation, secondary: true);
            player.SetSubtitleDelay(TimeSpan.FromMilliseconds(75));
            player.SetRate(1.25);
            player.Seek(TimeSpan.FromSeconds(2));
            await WaitFor(player, s => s.HasUserSeek && player.SubtitleText.Contains("Hello") &&
                player.SecondarySubtitleText == "Bonjour");
            player.SetPaused(true);
            await WaitFor(player, s => s.IsPaused);
            Assert.Equal(main, player.ExternalSubtitlePath);
            Assert.NotEqual(player.SubtitleId, player.SecondarySubtitleId);
            var goodTrack = player.SecondarySubtitleId;
            var invalid = Path.Combine(folder.FullName, "invalid.srt");
            await File.WriteAllTextAsync(invalid, "No timed cues");
            player.LoadSubtitle(invalid, secondary: true);
            await WaitFor(player, _ => player.SecondarySubtitleFailed);
            Assert.Equal(goodTrack, player.SecondarySubtitleId);
            Assert.Equal("Bonjour", player.SecondarySubtitleText);
            Assert.Equal(1.25, player.Rate);
            player.SetSubtitleDelay(TimeSpan.FromSeconds(10), secondary: true);
            await WaitFor(player, _ => player.SecondarySubtitleText == "");
            Assert.Equal(TimeSpan.FromMilliseconds(75), player.SubtitleDelay);
            for (int i = 0; i < 10; i++) player.LoadSubtitle(translation, secondary: true);
            player.SelectSubtitle(null, secondary: true);
            player.SelectSubtitle(null);
            await WaitFor(player, _ => player.SubtitleId == null && player.SecondarySubtitleId == null);
            Assert.False(player.SecondarySubtitleFailed);
            await Task.WhenAll(player.DisposeAsync().AsTask(), player.DisposeAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(player.SubtitleText);
            Assert.Empty(player.SecondarySubtitleText);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task RendererOptionsRespectAvailableHardwareAndRestoreDecoding()
    {
        await using var player = new FlyleafPlayer(Clip, 320, 180, paused: true, volume: 0);
        await WaitFor(player, s => s.IsReady);
        player.SetBrightness(.65f);
        player.SetBrightness(float.NaN);
        await WaitFor(player, _ => Math.Abs(player.Brightness - .65f) < .01);
        player.SetSuperResolution(true);
        player.SetBrightness(.5f);
        await WaitFor(player, _ => player.Brightness == .5f);
        Assert.Equal(player.SuperResolutionSupported, player.SuperResolutionRequested);
        player.SetSuperResolution(false);
        if (player.HardwareAvailable)
        {
            player.SetHardware(false);
            await WaitFor(player, _ => !player.HardwareEnabled);
            player.SetHardware(true);
            await WaitFor(player, _ => player.HardwareEnabled);
        }
        player.SetPaused(false);
        await WaitFor(player, s => s.Position.TotalMilliseconds > 150);
    }

    [Fact]
    public async Task ReopeningRestoresTracksAndDelaysWhileBrightnessFollowsTheProfileToAnotherVideo()
    {
        var folder = Directory.CreateTempSubdirectory();
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "captions.mkv");
        FlyleafPlayer Create() => new(file, 320, 180, paused: true, volume: 0, preferences:
            new PlaybackPreferences(new(new Nuvio.Windows.Playback.DpapiPlaybackPreferenceStore(folder.FullName)),
                new(1, "show", "episode", "Episode")));
        try
        {
            int audio, caption;
            await using (var first = Create())
            {
                await WaitFor(first, s => s.IsReady);
                audio = first.AudioTracks.Last().Id;
                caption = first.SubtitleTracks.Single(t => t.IsForced).Id;
                first.SelectAudio(audio);
                first.SelectSubtitle(caption);
                first.SetSubtitleDelay(TimeSpan.FromMilliseconds(150));
                first.SetSubtitleDelay(TimeSpan.FromMilliseconds(-350), secondary: true);
                first.SetBrightness(.6f);
                await WaitFor(first, _ => first.Brightness == .6f && first.AudioId == audio && first.SubtitleId == caption);
            }
            await using var second = Create();
            await WaitFor(second, s => s.IsReady);
            Assert.Equal(audio, second.AudioId);
            Assert.Equal(caption, second.SubtitleId);
            Assert.Equal(150, second.SubtitleDelay.TotalMilliseconds);
            Assert.Equal(-350, second.SecondarySubtitleDelay.TotalMilliseconds);
            Assert.Equal(.6f, second.Brightness);
            await using var another = new FlyleafPlayer(Clip, 320, 180, paused: true, volume: 0, preferences:
                new PlaybackPreferences(new(new Nuvio.Windows.Playback.DpapiPlaybackPreferenceStore(folder.FullName)),
                    new(1, "movie", "another", "Film")));
            await WaitFor(another, s => s.IsReady);
            Assert.Equal(.6f, another.Brightness);
            Assert.Equal(TimeSpan.Zero, another.SubtitleDelay);
        }
        finally { folder.Delete(true); }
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
