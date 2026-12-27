using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Playback;

public sealed class PlaybackProgressTests
{
    private static readonly PlaybackSession Movie = new(1, "movie", "video", "Film");

    [Theory]
    [InlineData(999, 121_000, false)]
    [InlineData(-1, -1, false)]
    [InlineData(1, 1, true)]
    [InlineData(120_999, 120_999, true)]
    [InlineData(100_000, 120_999, false)]
    public void PlaceholderOrPrematureSamplesDoNotReplaceProgress(long position, long duration, bool ended)
    {
        Assert.Null(PlaybackProgress.Capture(Movie, position, duration, ended, 1));
    }

    [Theory]
    [InlineData(1_000, 121_000, false, 1_000, false)]
    [InlineData(108_899, 121_000, false, 108_899, false)]
    [InlineData(108_900, 121_000, false, 121_000, true)]
    [InlineData(30_000, 200_000, true, 200_000, true)]
    [InlineData(60_000, 0, false, 60_000, false)]
    [InlineData(-1, -1, true, 0, true)]
    public void CapturePreservesPlayerThresholds(long position, long duration, bool ended, long stored, bool complete)
    {
        var entry = PlaybackProgress.Capture(Movie, position, duration, ended, 1);
        Assert.NotNull(entry);
        Assert.Equal(stored, entry.LastPositionMs);
        Assert.Equal(complete, entry.IsCompleted);
        Assert.Equal(complete ? 0 : stored, entry.ResumePosition(0));
        if (duration <= 0 && complete) Assert.Equal(100f, entry.ProgressPercent);
    }

    [Fact]
    public void RepeatedReadsReuseNormalizedRecordsWithoutSkippingRepairs()
    {
        var partial = new PlaybackProgress(Movie, "opaque", 42_000, 180_000, 7, false);
        Assert.Same(partial, partial.Normalize());
        var manual = partial.MarkWatched(true, 9);
        Assert.Same(manual, manual.Normalize());
        var legacy = new PlaybackProgress(Movie, " ", -1, 0, 12, true);
        var repaired = legacy.Normalize();
        Assert.Equal(Movie.DefaultProgressKey(), repaired.ProgressKey);
        Assert.Equal(0, repaired.LastPositionMs);
        Assert.Equal(100f, repaired.ProgressPercent);
        Assert.Equal(new WatchedHistory(1, 12), repaired.Watched);
        Assert.Same(repaired, repaired.Normalize());
    }

    [Fact]
    public void NormalizingAProviderCompletionPreservesItsReportedPosition()
    {
        var raw = new PlaybackProgress(Movie, "opaque", 940_000, 1_000_000, 1, false, 94);
        var entry = raw.Normalize();
        Assert.True(entry.IsCompleted);
        Assert.Equal(940_000, entry.LastPositionMs);
        Assert.Equal(94f, entry.ProgressPercent);
        Assert.Equal(entry, entry.Normalize());
        Assert.Equal(0, raw.ResumePosition(1_000_000));
    }

    [Fact]
    public void ResumeUsesPercentOnlyWhenTheSavedPositionLacksTiming()
    {
        var remote = new PlaybackProgress(Movie, "opaque", -50, 0, 1, false, 20);
        Assert.Equal(40_000, remote.ResumePosition(200_000));
        Assert.Equal(0, (remote with { HistoryOnly = true }).ResumePosition(200_000));
        Assert.Equal(0, remote.Normalize().LastPositionMs);

        var known = remote with { LastPositionMs = 80_000, DurationMs = 180_000 };
        Assert.Equal(80_000, known.ResumePosition(0));
        Assert.Equal(50_000, known.ResumePosition(50_000));
        Assert.Equal(80_000, known.ResumePosition(360_000));
    }

    [Fact]
    public void VideoAliasesMatchOnlyWithinTheSameProfileAndLogicalEpisode()
    {
        var episode = new PlaybackSession(1, "show", "shared", "Title", 1, 2);
        var exact = new PlaybackProgress(episode, "opaque-a", 50_000, 180_000, 1, false);
        var newer = exact with
        {
            Session = episode with { VideoId = "changed" }, ProgressKey = "opaque-b", LastUpdatedEpochMs = 2
        };
        Assert.Equal("show_s1e2", episode.DefaultProgressKey());
        Assert.Equal("movie", Movie.DefaultProgressKey());
        Assert.Equal(exact, episode.FindProgress([newer, exact]));
        Assert.Equal(newer, (episode with { VideoId = "other" }).FindProgress([exact, newer]));
        Assert.Null((episode with { ProfileId = 2 }).FindProgress([exact]));
        Assert.Null((episode with { EpisodeNumber = 3 }).FindProgress([exact]));
        Assert.Null((episode with { ParentMetaId = "different" }).FindProgress([exact]));
        Assert.Null((episode with { SeasonNumber = null, EpisodeNumber = null }).FindProgress([exact]));
    }

    [Fact]
    public void CompletionBreaksAnOtherwiseIdenticalTieInEitherOrder()
    {
        var entry = new PlaybackProgress(Movie, "opaque", 5_000, 180_000, 1, false);
        var complete = entry with { IsCompleted = true };
        Assert.Equal(complete, Movie.FindProgress([entry, complete]));
        Assert.Equal(complete, Movie.FindProgress([complete, entry]));
    }
}
