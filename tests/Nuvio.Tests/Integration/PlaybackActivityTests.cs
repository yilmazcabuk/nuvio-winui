using Nuvio.Application.Player;
using Nuvio.Domain.Playback;
using Nuvio.Windows.Integration;

namespace Nuvio.Tests.Integration;

public sealed class PlaybackActivityTests
{
    private static readonly PlaybackSession Session = new(1, "private", "private", "Synthetic", 2, 3) { IsCatalog = true };
    private static readonly PlaybackSnapshot Playing = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(180), true,
        false, false, 1, null);

    [Fact]
    public void TimelineAndTrayRequireAReadySeekableSourceWithKnownDuration()
    {
        Assert.True(PlaybackActivity.From(Session, Playing).CanSeek);
        Assert.True(PlaybackActivity.From(Session, Playing with { IsPaused = true }).CanSeek);
        foreach (var source in new[]
        {
            Playing with { IsSeekable = false }, Playing with { Duration = TimeSpan.Zero },
            Playing with { IsReady = false }, Playing with { IsEnded = true }, Playing with { Error = "test" }
        })
        {
            Assert.False(source.CanSeek);
            Assert.False(PlaybackActivity.From(Session, source).CanSeek);
        }
    }

    [Fact]
    public void WakeIsHeldOnlyWhilePlayingOnTheOwningThread()
    {
        var requests = new List<uint>();
        using var display = new DisplayWake(flags => { requests.Add(flags); return 1; });
        void Push(PlaybackSnapshot state) => display.Update(PlaybackActivity.From(Session, state));
        Push(default);
        Push(Playing);
        Push(Playing);
        Push(Playing with { IsPaused = true });
        Push(Playing);
        Push(Playing with { IsEnded = true });
        Push(Playing);
        Push(Playing with { Error = "synthetic" });
        Push(Playing);
        display.Dispose();
        display.Dispose();
        Assert.Equal(new uint[] { 0x80000003, 0x80000000, 0x80000003, 0x80000000,
            0x80000003, 0x80000000, 0x80000003, 0x80000000 }, requests);
    }

    [Fact]
    public void HidingOrMinimizingReleasesOnlyDisplayWakeAndVisiblePipRestoresIt()
    {
        var requests = new List<uint>();
        using var display = new DisplayWake(flags => { requests.Add(flags); return 1; });
        var playing = PlaybackActivity.From(Session, Playing);
        display.Update(playing);
        display.Update(playing, windowVisible: false);
        display.Update(playing, windowVisible: false);
        display.Update(playing, windowVisible: true);
        display.Update(playing, windowVisible: true, minimized: true);
        display.Update(playing, windowVisible: true, minimized: false);
        display.Update(playing with { Playing = false }, windowVisible: true);
        display.Update(playing with { Playing = false }, windowVisible: false);
        display.Update(playing);
        display.Dispose();
        Assert.Equal(new uint[] { 0x80000003, 0x80000001, 0x80000003, 0x80000001,
            0x80000003, 0x80000000, 0x80000003, 0x80000000 }, requests);
    }

    [Fact]
    public void FailedWakeRequestsCanRetry()
    {
        int attempts = 0;
        using var display = new DisplayWake(_ => ++attempts == 1 ? 0u : 1u);
        var value = PlaybackActivity.From(Session, Playing);
        display.Update(value);
        display.Update(value);
        display.Update(value);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void TrayLabelsAndPresenceOmitLocalPathsAndIds()
    {
        Assert.Equal("Not playing", PlaybackActivity.Idle.TrayStatus);
        var value = PlaybackActivity.From(Session, Playing);
        Assert.Equal("Playing: Synthetic", value.TrayStatus);
        Assert.Equal("S2, E3", value.Episode);
        Assert.DoesNotContain("private", value.ToString());
        var local = Session with { IsCatalog = false, Title = @"C:\secret\name.mkv" };
        var hidden = PlaybackActivity.From(local, Playing with { IsPaused = true });
        Assert.Equal("Paused: Local video", hidden.TrayStatus);
        Assert.Null(hidden.Episode);
        Assert.DoesNotContain("secret", hidden.ToString());
        Assert.Equal("Video", PlaybackActivity.From(Session with { Title = "https://test.invalid/token" }, Playing).Title);
        var longName = PlaybackActivity.From(Session with { Title = new string('A', 38) + "🎵123" }, Playing);
        Assert.Equal("Playing: " + new string('A', 38) + "…", longName.TrayStatus);
    }

    [Fact]
    public void UnavailableTrayCannotHideTheOnlyWindow()
    {
        using var icon = new TrayIcon(0, Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ico"), _ => Assert.Fail());
        icon.Update(PlaybackActivity.Idle);
        Assert.False(icon.Installed);
        Assert.False(icon.CanHide());
    }
}
