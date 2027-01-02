using System.Globalization;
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
    public void CatalogSearchRanksExactTitlesAcrossSourcesWhileKeepingSavedProgress()
    {
        var saved = Movie("Planet Earth II", 1);
        var broad = Movie("Escape from Planet Earth", 2);
        var series = new LibraryTitle("id", "series", "Planet Earth");
        var film = new LibraryTitle("id", "movie", "Planet Earth");
        var live = new LibraryTitle("another", "movie", "Planet Earth Live");
        var results = LibraryQuery.SearchCatalog([broad, saved], " planet EARTH ",
            [saved.Title, film, series, series, live]);
        Assert.Equal([film, series, saved.Title, live, broad.Title],
            results.Select(entry => entry.Title));
        Assert.Same(saved, results[2]);
        Assert.False(results[0].InLibrary);
        Assert.Same(broad, results[^1]);
    }

    [Fact]
    public void DisplayTextUsesTheUiCultureForSearchRankingAndGenreFilters()
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
            var exact = Saved("id", "Amélie");
            var prefix = Saved("prefix", "Amélie au Japon");
            var other = Saved("other", "Une Amélie");
            var comedy = new LibraryEntry(new("genre", "movie", "Paris") { Genres = ["Comédie"] }, null, null);
            LibraryEntry[] entries = [other, prefix, exact, comedy];
            Assert.Equal([exact, prefix, other], LibraryQuery.SearchCatalog(entries, " AMELIE ", []));
            Assert.Same(comedy, Assert.Single(LibraryQuery.Search(entries, "comedie")));
            Assert.Same(comedy, Assert.Single(LibraryQuery.FilterSaved(entries, "paris", "movie", "COMEDIE")));
            Assert.Single(new[] { "Comédie", "COMEDIE" }.Distinct(LibraryQuery.GenreComparer));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr-TR");
            var city = Saved("istanbul", "İstanbul");
            Assert.Same(city, Assert.Single(LibraryQuery.Search([city], "istanbul")));
            Assert.Same(city, Assert.Single(LibraryQuery.FilterSaved([city], "istanbul", null, null)));
            Assert.Empty(LibraryQuery.Search([Saved("other", "Istanbul")], "istanbul"));
        }
        finally { CultureInfo.CurrentUICulture = original; }
    }

    [Fact]
    public void FirstAndLaterProviderPagesResolveAliasesWithoutFoldingCatalogIds()
    {
        var saved = Movie("Le Fabuleux Destin", 2);
        var alias = new LibraryTitle(saved.Title.ContentId, "MOVIE", "Amélie");
        var otherType = alias with { ContentType = "series" };
        var otherId = alias with { ContentId = saved.Title.ContentId.ToLowerInvariant() };
        var hits = new[] { alias, otherType, otherId, alias };
        foreach (var page in new[] { LibraryQuery.SearchCatalog([saved], "Amelie", hits),
                     LibraryQuery.CatalogPage([saved], hits).ToArray() })
        {
            Assert.Equal(3, page.Count);
            Assert.Same(saved, page[0]);
            Assert.Same(saved.Progress, page[0].Progress);
            Assert.Same(otherType, page[1].Title);
            Assert.Same(otherId, page[2].Title);
            Assert.All(page.Skip(1), entry =>
            {
                Assert.False(entry.InLibrary);
                Assert.Null(entry.Progress);
            });
        }
        var folder = new LibraryEntry(alias, null, null) { InLibrary = false };
        Assert.Same(saved, Assert.Single(LibraryQuery.SearchCatalog([saved, folder], "Amelie", [])));
        var unsaved = saved with { InLibrary = false };
        Assert.Same(unsaved, Assert.Single(LibraryQuery.CatalogPage([unsaved], hits.Take(1))));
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
        Assert.Equal(expected, LibraryQuery.Saved(entries, new()));
    }

    private static LibraryEntry Saved(string id, string name, long added = 0) =>
        new(new LibraryTitle(id, "movie", name) { AddedAt = added }, null, null);

    [Fact]
    public void DefaultReusesUndatedOrAlreadyNewestFirstShelves()
    {
        var undated = new[] { Saved("z", "Zulu"), Saved("a", "Alpha") };
        Assert.Same(undated, LibraryQuery.Saved(undated, new()));
        var dated = new[] { Saved("z", "Zulu", 3), Saved("a", "Alpha", 1) };
        Assert.Same(dated, LibraryQuery.Saved(dated, new()));
        var discovery = Saved("new", "Discovery", 4) with { InLibrary = false };
        Assert.Equal(undated, LibraryQuery.Saved([discovery, .. undated], new()));
        Assert.Equal(dated, LibraryQuery.Saved([dated[1], discovery, dated[0]], new()));
    }

    [Theory]
    [InlineData(LibrarySort.TitleAscending)]
    [InlineData(LibrarySort.TitleDescending)]
    public void EqualPreparedTitlesUseAscendingCaseSensitiveIds(LibrarySort sort)
    {
        var entries = new[] { Saved("z", "THE\t  Orbit"), Saved("a", "orbit"), Saved("B", "An ORBIT") };
        Assert.Equal([entries[2], entries[1], entries[0]], LibraryQuery.Saved(entries, new(Sort: sort)));
    }

    [Fact]
    public void TitleOrderUsesLowercaseOrdinalKeysWithJvmArticleSeparators()
    {
        var entries = new[]
        {
            Saved("island", "İstanbul"), Saved("north", "North"), Saved("Isthmus", "  "),
            Saved("sea", "The\u00a0Bay"), Saved("lost", "[Lost]"), Saved("bay", "\u00a0An\tBay")
        };
        Assert.Equal(["lost", "bay", "Isthmus", "island", "north", "sea"],
            LibraryQuery.Saved(entries, new(Sort: LibrarySort.TitleAscending)).Select(e => e.Title.ContentId));
    }

    [Theory]
    [InlineData(LibrarySort.Default)]
    [InlineData(LibrarySort.AddedDescending)]
    [InlineData(LibrarySort.AddedAscending)]
    public void DateTiesUseUntrimmedLowercaseTitleBeforeId(LibrarySort sort)
    {
        var entries = new[]
        {
            Saved("a", "The Ant", 2), Saved("z", "BEE", 2), Saved("y", "bee", 2),
            Saved("x", "[lost]", 2), Saved("w", " Zebra", 2)
        };
        Assert.Equal(["w", "x", "y", "z", "a"],
            LibraryQuery.Saved(entries, new(Sort: sort)).Select(e => e.Title.ContentId));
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
    public void PreviewRespectsWatchStatusSearchKindAndGenreWithoutChangingSavedOrder()
    {
        var first = Movie("An Ocean", 1);
        var otherKind = first with { Title = new("1", "series", "Ocean") { Genres = ["Documentary"] } };
        var otherGenre = first with { Title = new("2", "movie", "Ocean") { Genres = ["Drama"] } };
        var otherTitle = Movie("Mountain", 1);
        var watched = Movie("Ocean", 1, 147);
        var second = Movie("Ocean Blue", 1);
        LibraryEntry[] source = [first, otherKind, watched, otherTitle, second, otherGenre];
        var saved = LibraryQuery.Saved(source, new(Sort: LibrarySort.TitleDescending, Filter: LibraryFilter.Unwatched));
        var order = saved.ToArray();

        var preview = LibraryQuery.FilterSaved(saved, " OCEAN ", "movie", "documentary");
        Assert.Same(second, preview.First());
        Assert.Equal([second, first], preview);
        Assert.Same(saved, LibraryQuery.FilterSaved(saved, " ", null, null));
        Assert.Equal(order, saved);
        Assert.Empty(LibraryQuery.FilterSaved(saved, "Ocean", "series", "Drama"));
        Assert.Equal([otherKind], LibraryQuery.FilterSaved(saved, "DOCU", "series", null));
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
