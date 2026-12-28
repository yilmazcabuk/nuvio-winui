using Nuvio.Application.Catalog;
using Nuvio.Application.Library;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Catalog;

public sealed class CatalogFeedTests
{
    private static SavedCatalog Addon(string name, params LibraryTitle[] cache) => new(name, cache)
    {
        Catalogs = [new AddonCatalog("movie", "movies", false) { SupportsSearch = true, SupportsSkip = true }]
    };
    private static LibraryTitle Film(string name) => new(name, "movie", name);

    [Fact]
    public async Task CachedRowsAreImmediateAndLatePagesCannotReplaceTheFirstBanner()
    {
        var source = new Source();
        var feed = new CatalogFeed(new(source), [Addon("slow"), Addon("cached", Film("Warm")), Addon("ready")]);
        Assert.Equal("Warm", feed.Rows[1].Titles[0].Name);
        var load = feed.LoadAsync(_ => { }, default);
        Assert.True(feed.Rows[0].Loading);
        Assert.Equal("ready", feed.Rows[2].Titles[0].Name);
        source.Slow.SetResult(new([Film("late")], 1));
        await load;
        Assert.Equal("Warm", feed.Banner!.Name);
        Assert.Equal("late", feed.Rows[0].Titles[0].Name);
    }

    [Fact]
    public async Task FailedAppendKeepsCursorAndDataAndDuplicateClicksRequestOnlyOnce()
    {
        var source = new Source();
        var pages = new CatalogPages(source);
        var row = new CatalogFeed(pages, [Addon("films")]).Rows[0];
        await row.LoadAsync(pages, default);
        await row.LoadAsync(pages, default);
        Assert.True(row.Failed);
        Assert.Equal("films", Assert.Single(row.Titles).Name);
        var retry = row.LoadAsync(pages, default);
        await row.LoadAsync(pages, default);
        source.Slow.SetResult(new([Film("films"), Film("page 2")], 2));
        await retry;
        Assert.Equal([0, 1, 1], source.Offsets);
        Assert.False(row.Failed);
        Assert.Equal(2, row.Titles.Count);
    }

    [Fact]
    public async Task DisabledAndBrowseOnlyProvidersNeverReceiveSearchQueries()
    {
        var source = new Source();
        var disabled = new SavedCatalog("disabled", []) { Enabled = false, Catalogs = Addon("disabled").Catalogs };
        var browse = new SavedCatalog("browse", []) { Catalogs = [new("movie", "top", false)] };
        var search = new CatalogSearch(new(source), [disabled, browse]);
        Assert.False(search.HasSources);
        int updates = 0;
        await search.SearchAsync("planet", (titles, failed) =>
        {
            updates++;
            Assert.Empty(titles);
            Assert.False(failed);
        }, default);
        Assert.Equal(1, updates);
        Assert.Empty(source.Offsets);
    }

    [Fact]
    public async Task SearchOrdersPartialSuccessAndCancelsSupersededRequests()
    {
        var source = new Source();
        var search = new CatalogSearch(new(source), [Addon("slow"), Addon("fails"), Addon("fast")]);
        var snapshots = new List<string>();
        var old = search.SearchAsync("old", (titles, _) => snapshots.Add(string.Join(',', titles.Select(t => t.Name))), default);
        Assert.Equal("fast", snapshots.Last());
        var current = search.SearchAsync("new", (titles, _) => snapshots.Add(string.Join(',', titles.Select(t => t.Name))), default);
        await old;
        var before = snapshots.Count;
        source.Slow.SetResult(new([Film("first")], 1));
        await current;
        Assert.Equal(before + 1, snapshots.Count);
        Assert.Equal("first,fast", snapshots.Last());
        await search.SearchAsync(" ", (titles, _) => Assert.Empty(titles), default);
    }

    private sealed class Source : ICatalogPages
    {
        public readonly List<int> Offsets = [];
        public readonly TaskCompletionSource<CatalogPage> Slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<CatalogPage> ReadAsync(CatalogRequest request, CancellationToken ct)
        {
            Offsets.Add(request.Offset);
            if (request.Manifest == "fails" || request.Offset > 0 && Offsets.Count == 2)
                throw new StreamDiscoveryException("Unavailable");
            if (request.Manifest == "slow" || request.Offset > 0) return Slow.Task;
            return Task.FromResult(new CatalogPage([Film(request.Manifest)], 1));
        }
    }
}
