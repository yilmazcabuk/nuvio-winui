using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Library;

public sealed class BrowseLibraryTests
{
    [Fact]
    public void CatalogUsesTheLatestEpisodeWithAnExactTypeAndId()
    {
        var show = new LibraryTitle("ID", "series", "Show");
        var film = new LibraryTitle("ID", "movie", "Film");
        var distinct = new LibraryTitle("id", "series", "Other show");
        var episode = new PlaybackSession(1, "ID", "ep-2", "Show", 1, 2) { IsCatalog = true };
        var recent = PlaybackProgress.Capture(episode, 12_000, 150_000, false, 10)!;
        var prior = PlaybackProgress.Capture(episode with { EpisodeNumber = 1 }, 9_000, 150_000, false, 5)!;
        var results = BrowseLibrary.Project([], [recent, prior], [show, film, distinct]);
        Assert.Same(recent, results[0].Progress);
        Assert.Same(prior, results[0].ProgressFor(new("new-provider-id", 1, 1, "One")));
        Assert.Null(results[0].ProgressFor(new("ep-2", 2, 2, "Another season")));
        Assert.Null(results[1].ProgressFor(new("ep-2", 1, 2, "Two")));
        Assert.Null(results[2].ProgressFor(new("ep-2", 1, 2, "Two")));
        Assert.Null(results[1].Progress);
        Assert.Null(results[2].Progress);
        Assert.Same(results[0], Assert.Single(LibraryQuery.ContinueWatching(results)));
    }

    [Fact]
    public void LocalProgressUsesThePathDespiteDuplicateTitles()
    {
        var first = new LocalVideo(@"C:\First\Episode.mp4", "Episode");
        var second = new LocalVideo(@"C:\Second\Episode.mp4", "Episode");
        var id = first.Path.ToUpperInvariant();
        var session = new PlaybackSession(1, id, id, "Episode");
        var current = PlaybackProgress.Capture(session, 32000, 150000, false, 200)!;
        var older = PlaybackProgress.Capture(session, 25000, 150000, false, 100)!;
        var remote = new LibraryTitle("remote", "movie", "Episode");
        var results = BrowseLibrary.Project([first, second], [current, older], [remote]);
        Assert.Same(current, results[0].Progress);
        Assert.True(results[0].CanResume);
        Assert.Null(results[1].Progress);
        Assert.Same(remote, results[2].Title);
        Assert.False(results[2].CanResume);
        Assert.Null(results[2].File);
    }
}
