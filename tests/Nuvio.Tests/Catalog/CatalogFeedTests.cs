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

    [Fact]
    public async Task SearchAppendsOneStableDistinctBatchForRepeatedEndOfListEvents()
    {
        var slow = new TaskCompletionSource<CatalogPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new QueryPages(request => request.Offset == 0
            ? Task.FromResult(new CatalogPage([Film(request.Manifest)], 2))
            : request.Manifest == "first" ? slow.Task
            : Task.FromResult(new CatalogPage([Film("shared"), Film("last")], 2)));
        var single = new SavedCatalog("single", [])
        {
            Catalogs = [new("movie", "search", true) { SupportsSearch = true }]
        };
        var search = new CatalogSearch(new(source), [Addon("first"), Addon("second"), single]);
        await search.SearchAsync("  term  ", (_, _) => { }, default);
        Assert.True(search.CanPage);
        var updates = new List<IReadOnlyList<LibraryTitle>>();
        var loading = search.LoadNextAsync((items, _) => updates.Add(items), default);
        Assert.False(search.CanPage);
        await search.LoadNextAsync((_, _) => Assert.Fail("Duplicate batch"), default);
        Assert.Empty(updates);
        slow.SetResult(new([Film("first"), Film("new"), Film("shared")], 3));
        await loading;
        Assert.Equal(["first", "second", "single", "new", "shared", "last"],
            Assert.Single(updates).Select(t => t.Name));
        Assert.Equal([0, 0, 0, 2, 2], source.Requests.Select(r => r.Offset));
        Assert.All(source.Requests, r => Assert.Equal("term", r.Query));
        Assert.Single(source.Requests, r => r.Manifest == "single");
    }

    [Fact]
    public async Task FailedSearchPagesRequireRetryAndKeepTheFailedProvidersCursor()
    {
        var attempts = 0;
        var source = new QueryPages(request =>
        {
            if (request.Offset == 0) return Task.FromResult(new CatalogPage([Film(request.Manifest)], 1));
            if (request.Manifest == "ready") return Task.FromResult(new CatalogPage([], 0));
            if (++attempts == 1) throw new StreamDiscoveryException("Offline");
            return Task.FromResult(new CatalogPage([Film("recovered")], 1));
        });
        var search = new CatalogSearch(new(source), [Addon("failed"), Addon("ready")]);
        await search.SearchAsync("term", (_, _) => { }, default);
        await search.LoadNextAsync((items, failed) =>
        {
            Assert.True(failed);
            Assert.Equal(["failed", "ready"], items.Select(t => t.Name));
        }, default);
        Assert.False(search.CanPage);
        Assert.True(search.CanRetry);
        await search.LoadNextAsync((_, _) => Assert.Fail("Automatic retry"), default);
        await search.LoadNextAsync((items, failed) =>
        {
            Assert.False(failed);
            Assert.Equal(["failed", "ready", "recovered"], items.Select(t => t.Name));
        }, default, retry: true);
        Assert.True(search.CanPage);
        Assert.False(search.CanRetry);
        Assert.Equal([0, 0, 1, 1, 1], source.Requests.Select(r => r.Offset));
        Assert.Equal("failed", source.Requests.Last().Manifest);
    }

    [Theory]
    [InlineData("")]
    [InlineData("new")]
    public async Task ChangingOrClearingSearchDiscardsPendingPages(string replacement)
    {
        var slow = new TaskCompletionSource<CatalogPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new QueryPages(request => request.Offset > 0
            ? slow.Task : Task.FromResult(new CatalogPage([Film(request.Query)], 1)));
        var search = new CatalogSearch(new(source), [Addon("provider")]);
        await search.SearchAsync("old", (_, _) => { }, default);
        var loading = search.LoadNextAsync((_, _) => Assert.Fail("Old page was published"), default);
        Assert.False(loading.IsCompleted);
        await search.SearchAsync(replacement, (items, _) =>
            Assert.Equal(replacement, string.Join(',', items.Select(t => t.Name))), default);
        await loading.WaitAsync(TimeSpan.FromSeconds(3));
        slow.SetResult(new([Film("obsolete")], 1));
        Assert.Equal(replacement.Length != 0, search.CanPage);
        Assert.False(search.CanRetry);
    }

    private sealed class QueryPages(Func<CatalogRequest, Task<CatalogPage>> read) : ICatalogPages
    {
        public readonly List<CatalogRequest> Requests = [];
        public Task<CatalogPage> ReadAsync(CatalogRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return read(request);
        }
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
