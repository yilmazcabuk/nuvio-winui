using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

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
    public void LibrarySortStripsEnglishArticlesOnceWithoutChangingSearchOrder()
    {
        var entries = new[] { Movie("  THE  Wolf", 5), Movie("An Autumn", 3), Movie("A Zebra", 1),
            Movie("Autumn", 4), Movie("Unsaved", 2) with { InLibrary = false } };
        var sorted = LibraryQuery.Saved(entries, new(Sort: LibrarySort.TitleAscending));
        Assert.Equal([entries[1], entries[3], entries[0], entries[2]], sorted);
        Assert.Equal(entries, LibraryQuery.Search(entries, ""));
        Assert.Equal(entries[..4], LibraryQuery.Saved(entries, new()));
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(10000)]
    public void RecentlyAddedHasDeterministicTieBreaks(int count)
    {
        var entries = Enumerable.Range(0, count).Select(index => new LibraryEntry(
            new LibraryTitle($"id-{index:D5}", "movie", $"Movie {index % 23:D2}") { AddedAt = index % 7 },
            null, null)).Reverse().ToArray();
        var expected = entries.OrderByDescending(e => e.Title.AddedAt)
            .ThenBy(e => e.Title.Name, StringComparer.Ordinal)
            .ThenBy(e => e.Title.ContentId, StringComparer.Ordinal);
        Assert.Equal(expected, LibraryQuery.Saved(entries, new(Sort: LibrarySort.AddedDescending)));
        Assert.Same(entries, LibraryQuery.Saved(entries, new()));
    }

    [Fact]
    public void APartialReplayRetainsTheWatchedFilter()
    {
        var movie = Movie("Repeat", 3);
        var replay = movie with { Progress = movie.Progress! with { Watched = new(1, 1) } };
        LibraryEntry[] items = [movie, replay, Movie("Complete", 4, 147)];
        Assert.Equal(items[1..], LibraryQuery.Saved(items, new(Filter: LibraryFilter.Watched)));
        Assert.Same(movie, Assert.Single(LibraryQuery.Saved(items, new(Filter: LibraryFilter.Unwatched))));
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
