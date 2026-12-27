using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Playback;

public sealed class HistoryStateTests
{
    private static readonly PlaybackSession Movie = new(2, "movie", "movie", "Test") { IsCatalog = true };
    private static PlaybackProgress Partial => PlaybackProgress.Capture(Movie, 5000, 180000, false, 1000)!;

    [Fact]
    public void LocalFilesAndExistingProfileCopiesDoNotBecomeUploads()
    {
        var state = HistoryState.FromLocal([Partial]);
        var local = Movie with { IsCatalog = false };
        state = state.Edit(Partial with { Session = local }, 10);
        Assert.Equal(2, state.Rows.Count);
        Assert.All(state.Rows, r => Assert.Equal((0, 0), (r.ProgressRevision, r.WatchedRevision)));
    }

    [Theory]
    [InlineData(" key ")]
    [InlineData("..")]
    [InlineData("https://provider.invalid/play?token=example")]
    [InlineData(@"C:\Video\one.mkv")]
    public void NonPortableKeysStayOnThisComputer(string key)
    {
        var state = HistoryState.FromLocal([]).Edit(Partial with { ProgressKey = key }, 1);
        Assert.Equal(0, Assert.Single(state.Rows).ProgressRevision);
        var session = Movie with { VideoId = key };
        Assert.False(new HistoryRow(Partial with { Session = session }).CanUpload());
    }

    [Fact]
    public void InvalidUtf16CannotReplaceAnExistingKeyOnJsonRoundTrip()
    {
        var original = Partial with { ProgressKey = "id-\uFFFD" };
        var state = HistoryState.FromLocal([original]);
        Assert.Throws<HistoryConflictException>(() => state.Edit(Partial with { ProgressKey = "id-\uD800" }, 10));
        Assert.Throws<HistoryConflictException>(() => state.Edit(Partial with
            { Session = Movie with { ParentMetaId = "id-\uDC00" } }, 10));
        Assert.Equal(original, Assert.Single(state.Rows).Value);
        Assert.True(HistoryIdentity.SafeToken("id-\U0001F30D"));
    }

    [Fact]
    public void IndependentRevisionChecksKeepTheLatestEdit()
    {
        var state = HistoryState.FromLocal([]).Edit(Partial, 1000);
        var old = state.Rows;
        var done = Partial.MarkWatched(true, 2000);
        state = state.Edit(done, 2000).Acknowledge(old, watched: false);
        var mark = Assert.Single(state.Rows);
        Assert.Equal(2, mark.ProgressRevision);
        Assert.Equal(2, mark.WatchedRevision);
        Assert.True(mark.RemovesProgress());
        var undo = state.Edit(done.MarkWatched(false, 3000), 3000)
            .Acknowledge([mark], watched: true).Acknowledge([mark], watched: false);
        var latest = Assert.Single(undo.Rows);
        Assert.Equal(3, latest.ProgressRevision);
        Assert.Equal(3, latest.WatchedRevision);
        Assert.Equal(5000, latest.AsProgress().Position);
        Assert.Null(latest.Value.Watched);
        Assert.Same(undo, undo.Edit(latest.Value, 4000));
    }

    [Fact]
    public void AStorageKeyCannotMoveFromAMovieToAnEpisode()
    {
        var state = HistoryState.FromLocal([]).Edit(Partial with { ProgressKey = "show_s1e2" }, 1);
        var episode = new PlaybackSession(2, "show", "v", "Episode", 1, 2) { IsCatalog = true };
        Assert.Throws<HistoryConflictException>(() => state.Edit(
            PlaybackProgress.Capture(episode, 5000, 180000, false, 2)!, 2));
    }

    [Fact]
    public void DisplayAliasesPreserveEpisodeIdentity()
    {
        var id = new HistoryIdentity("Show", 0, 2);
        Assert.Equal(id, HistoryIdentity.ForCatalog(" TVShow ", "Show", 0, 2));
        Assert.Equal(id, HistoryIdentity.ForCatalog("anime", "Show", 0, 2));
        Assert.Null(HistoryIdentity.ForCatalog("series", "Show", null, null));
        Assert.Null(HistoryIdentity.ForCatalog("movie", "Show", 0, 2));
        Assert.Equal(1_704_067_200_000, HistoryIdentity.WatchedMilliseconds(20240101000000));
    }
}
