using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Library;

public sealed class LibraryQueryTests
{
    private static LibraryEntry Movie(string name, long updated, int seconds = 30)
    {
        var title = new LibraryTitle(name, "movie", name) { Genres = ["Documentary"] };
        var session = new PlaybackSession(1, name, name, name);
        return new(title, null, PlaybackProgress.Capture(session, seconds * 1000, 150_000, false, updated));
    }

    [Fact]
    public void ContinueWatchingOrdersByActivitySkippingFinishedTitles()
    {
        var older = Movie("A", 5);
        var newer = Movie("B", 9);
        var watched = Movie("C", 10, 147);
        var history = older with { Progress = older.Progress! with { HistoryOnly = true } };
        Assert.Equal([newer, older], LibraryQuery.ContinueWatching([older, watched, history, newer]));
    }

    [Fact]
    public void SearchPreservesOrderAcrossTitlesOrGenres()
    {
        LibraryEntry[] titles = [Movie("Blue", 2), Movie("Red", 1)];
        Assert.Same(titles, LibraryQuery.Search(titles, "  "));
        Assert.Equal(titles, LibraryQuery.Search(titles, " docU "));
        Assert.Same(titles[0], Assert.Single(LibraryQuery.Search(titles, "BLUE")));
        Assert.Empty(LibraryQuery.Search(titles, "Other"));
    }
}
