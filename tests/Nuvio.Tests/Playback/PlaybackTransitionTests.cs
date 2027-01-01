using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Playback;

public sealed partial class PlaybackCoordinatorTests
{
    [Theory]
    [InlineData(40, 21, false)]
    [InlineData(92, 0, true)]
    [InlineData(95, 130, true)]
    public async Task ChangingSourcesRestoresExactTimePauseAndVolumeWithoutCountingAnotherView(
        int minute, int volume, bool paused)
    {
        var first = Create();
        await first.OpenAsync(Request);
        var clock = TimeSpan.FromMinutes(minute) + TimeSpan.FromMilliseconds(345);
        factory.Player.Snapshot = new(clock, TimeSpan.FromMinutes(100), true, paused, false, volume, null);
        var transition = Assert.IsType<PlaybackTransition>(first.CaptureTransition(21));
        await first.CloseAsync();
        Assert.Equal(minute >= 90, store.Current!.IsCompleted);
        Assert.Equal(volume == 0 ? 21 : volume, transition.LastAudibleVolume);

        var next = new Factory();
        var second = new PlaybackCoordinator(new PlaybackProgressService(store, TimeProvider.System), next);
        var replacement = new PlaybackRequest(session with { VideoId = "different-provider" }, "next-source");
        var player = await second.OpenAsync(replacement.Continuing(transition));
        Assert.Equal(("next-source", clock), next.Request);
        Assert.Equal(paused, player.Snapshot.IsPaused);
        Assert.Equal(volume, player.Snapshot.Volume);
        next.Player.Snapshot = player.Snapshot with { Position = clock, Duration = TimeSpan.FromMinutes(100) };
        await second.CloseAsync();
        if (minute >= 90) Assert.Equal(1, store.Current.Watched?.PlayCount);
    }

    [Fact]
    public async Task DifferentEpisodesKeepTheirOwnResumeAndEofDoesNotPauseTheNextEpisode()
    {
        var episode = session with { SeasonNumber = 1, EpisodeNumber = 2, IsCatalog = true };
        var next = episode with { EpisodeNumber = 3 };
        var first = Create();
        await first.OpenAsync(new(episode, Source));
        factory.Player.Snapshot = factory.Player.Snapshot with { Volume = 0, IsEnded = true, IsPaused = true };
        var previous = Assert.IsType<PlaybackTransition>(first.CaptureTransition(35, ambientOverride: true));
        await first.CloseAsync();
        Assert.False(previous.Paused);
        Assert.Null(previous.Position);
        store.Current = new PlaybackProgress(next, next.DefaultProgressKey(), 25_000, 180_000, 1234, false);
        var nextFactory = new Factory();
        var second = new PlaybackCoordinator(new PlaybackProgressService(store, TimeProvider.System), nextFactory);
        var request = new PlaybackRequest(next, Source);
        var switched = request.Continuing(previous with { Position = TimeSpan.FromSeconds(137) });
        var player = await second.OpenAsync(switched);
        Assert.Equal(TimeSpan.FromSeconds(25), nextFactory.Request?.Item2);
        Assert.False(player.Snapshot.IsPaused);
        Assert.Equal(0, player.Snapshot.Volume);
        Assert.Equal(35, switched.Transition?.LastAudibleVolume);
        Assert.Null(switched.Transition?.AmbientOverride);
        await second.CloseAsync();
        Assert.Null(request.Continuing(previous with { Session = episode with { ProfileId = 3 } }).Transition);
        Assert.Null(request.Continuing(previous with { Session = episode with { ParentMetaId = "other" } }).Transition);
    }

    [Fact]
    public async Task RoomControlsTimeAndPauseWhileViewerKeepsMutedVolume()
    {
        var replacement = new PlaybackTransition(session, TimeSpan.FromSeconds(115), false, 0, 36);
        var coordinator = Create();
        var player = await coordinator.OpenAsync(Request.Continuing(replacement).ForParty());
        Assert.Equal(TimeSpan.Zero, factory.Request?.Item2);
        Assert.True(player.Snapshot.IsPaused);
        Assert.Equal(0, player.Snapshot.Volume);
        await coordinator.CloseAsync();
    }

    [Theory]
    [InlineData("buffering")]
    [InlineData("pending")]
    [InlineData("rejected")]
    [InlineData("interrupted")]
    public async Task RetryAndFinalCheckpointUseTheLastConfirmedFrame(string reason)
    {
        var coordinator = Create();
        await coordinator.OpenAsync(Request);
        var previous = new PlaybackSnapshot(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(100), true, true, false, 0, null);
        coordinator.Observe(previous);
        var target = TimeSpan.FromMinutes(93);
        var speculative = previous with
        {
            Position = target, IsBuffering = reason == "buffering", IsSeeking = reason == "pending",
            LastSeek = reason == "rejected" ? new SeekResult(1, target, false) : null,
            Error = reason == "interrupted" ? "Decoder stopped" : null
        };
        Assert.False(speculative.CanReportProgress);
        factory.Player.Snapshot = speculative;
        coordinator.Observe(speculative);
        var retry = Assert.IsType<PlaybackTransition>(coordinator.CaptureTransition(62, ambientOverride: false));
        Assert.False(Request.Continuing(retry).Transition?.AmbientOverride);
        Assert.Equal(previous.Position, retry.Position);
        Assert.True(retry.Paused);
        await coordinator.CloseAsync();
        Assert.False(store.Current!.IsCompleted);
        Assert.Equal(1_800_000, store.Current.LastPositionMs);
    }

    [Fact]
    public async Task SecondStartupFailureKeepsTheTransitionInsteadOfUsingTheWatchedBadge()
    {
        var previous = new PlaybackTransition(session, TimeSpan.FromMinutes(94), true, 0, 31);
        var coordinator = Create();
        await coordinator.OpenAsync(Request.Continuing(previous));
        factory.Player.Snapshot = factory.Player.Snapshot with { IsReady = false, Position = default, Error = "Unavailable" };
        Assert.Equal(previous, coordinator.CaptureTransition(31));
        await coordinator.CloseAsync();
        Assert.Empty(store.Writes);
    }
}
