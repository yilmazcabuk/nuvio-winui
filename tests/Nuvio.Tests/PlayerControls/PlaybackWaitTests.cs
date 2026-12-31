using Nuvio.Application.Player;
using Nuvio.Application.Player.Controls;

namespace Nuvio.Tests.PlayerControls;

public sealed class PlaybackWaitTests
{
    private static readonly PlaybackSnapshot Playing =
        new(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(200), true, false, false, 25, null);

    [Fact]
    public void BriefWaitsDoNotFlashAndLongStallsKeepPlaybackAlive()
    {
        var monitor = new PlaybackWait();
        var stall = Playing with { IsBuffering = true };
        monitor.Update(stall, 0);
        monitor.Update(stall, 449);
        Assert.Equal(PlaybackDelayKind.None, monitor.Kind);
        monitor.Update(Playing, 450);
        Assert.Equal(0, monitor.Interruptions);
        monitor.Update(stall, 500);
        monitor.Update(stall, 950);
        Assert.Equal(PlaybackDelayKind.Buffering, monitor.Kind);
        Assert.Equal(1, monitor.Interruptions);
        monitor.Update(stall, 10499);
        Assert.False(monitor.OfferRecovery);
        monitor.Update(stall, 10500);
        Assert.True(monitor.OfferRecovery);
        monitor.Update(Playing with { Position = TimeSpan.FromSeconds(21) }, 10700);
        Assert.False(monitor.OfferRecovery);
        Assert.Equal(10200, monitor.BufferingMs(20000));
        Assert.Equal(PlaybackDelayKind.None, monitor.Kind);
    }

    [Fact]
    public void OpeningSeekingAndIntentionalPausesAreSeparateFromBuffering()
    {
        var monitor = new PlaybackWait();
        var paused = Playing with { IsBuffering = true, IsPaused = true };
        monitor.Update(paused with { IsReady = false }, 0);
        Assert.Equal(PlaybackDelayKind.Opening, monitor.Kind);
        monitor.Update(paused with { IsSeeking = true }, 15000);
        Assert.Equal(PlaybackDelayKind.None, monitor.Kind);
        monitor.Update(paused with { IsSeeking = true }, 15500);
        Assert.Equal(PlaybackDelayKind.Seeking, monitor.Kind);
        Assert.False(monitor.OfferRecovery);
        monitor.Update(paused, 17000);
        monitor.Update(paused, 60000);
        Assert.Equal(PlaybackDelayKind.None, monitor.Kind);
        Assert.Equal(0, monitor.Interruptions);
    }

    [Fact]
    public void SilentStallHasAGracePeriodAndRoomWaitsDoNotTriggerRecovery()
    {
        var monitor = new PlaybackWait();
        monitor.Update(Playing, 0);
        monitor.Update(Playing, 100);
        monitor.Update(Playing, 1100);
        monitor.Update(Playing, 2100);
        monitor.Update(Playing, 3099);
        Assert.Equal(PlaybackDelayKind.None, monitor.Kind);
        monitor.Update(Playing, 3100);
        Assert.Equal(PlaybackDelayKind.Buffering, monitor.Kind);
        for (long t = 4100; t <= 10100; t += 1000) monitor.Update(Playing, t);
        Assert.True(monitor.OfferRecovery);
        monitor.Update(Playing, 10101, waitingForRoom: true);
        monitor.Update(Playing, 50000, waitingForRoom: true);
        Assert.Equal(PlaybackDelayKind.None, monitor.Kind);
        Assert.False(monitor.OfferRecovery);
    }

    [Fact]
    public void MissingSamplesAfterWindowSuspensionAreNotAStalledStream()
    {
        var monitor = new PlaybackWait();
        monitor.Update(Playing, 500);
        monitor.Update(Playing, 540);
        monitor.Update(Playing, 5000);
        Assert.Equal(PlaybackDelayKind.None, monitor.Kind);
        Assert.Equal(0, monitor.Interruptions);
    }
}
