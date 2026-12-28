using System.Net;
using System.Text.Json;
using Nuvio.Application.Catalog;
using Nuvio.Domain.Streams;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Tests.Catalog;

public sealed class CatalogPagesTests
{
    private static readonly CatalogRequest Films = new("https://example.test/private/manifest.json?key=one",
        new AddonCatalog("movie", "new:films", false) { SupportsSkip = true, SupportsSearch = true });

    [Fact]
    public async Task OnlyMatchingReadsShareTransportAndLastCancellationAbortsIt()
    {
        var source = new Deferred();
        var pages = new CatalogPages(source);
        using var a = new CancellationTokenSource();
        using var b = new CancellationTokenSource();
        var first = pages.LoadAsync(Films, a.Token);
        var second = pages.LoadAsync(Films, b.Token);
        var third = pages.LoadAsync(Films with { Offset = 10 }, b.Token);
        Assert.Equal(2, source.Calls.Count);
        a.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(source.Calls[0].IsCancellationRequested);
        b.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => third);
        Assert.All(source.Calls, token => Assert.True(token.IsCancellationRequested));
        source.Complete.SetResult(new([], 0));
        await pages.LoadAsync(Films, default);
        Assert.Equal(3, source.Calls.Count);
    }

    [Fact]
    public async Task SkipCountsFilteredRowsAndKeepsGoingAcrossEmptyOrOverlappingResults()
    {
        var handler = new Pages(
            """[{"id":"a","name":"A"},{"id":"x","type":"series","name":"Wrong kind"},{"id":"b","name":"B"}]""",
            """[{"id":"a","name":"A"},{"id":"b","name":"B"}]""",
            """[{"id":"x"},{"name":"No ID"}]""",
            """[{"id":"b","name":"B"}]""",
            """[{"id":"c","name":"C"}]""", "[]");
        using var source = new AddonStreamProvider(handler);
        var pages = new CatalogPages(source);
        var row = new CatalogRow(Films, []);
        for (int i = 0; i < 6; i++)
        {
            Assert.False(row.Finished);
            await row.LoadAsync(pages, default);
        }
        Assert.True(row.Finished);
        Assert.Equal(["a", "b"], row.FirstPage.Select(item => item.ContentId));
        Assert.Equal(["a", "b", "c"], row.Titles.Select(item => item.ContentId));
        Assert.Equal([0, 3, 5, 7, 8, 9], handler.Offsets);
    }

    [Fact]
    public async Task CursorStopsAtTheParsedPrefixAndDetectsASkipIgnoringProvider()
    {
        var metas = JsonSerializer.Serialize(Enumerable.Range(1, 102).Select(i => new { id = i.ToString(), name = "Film" }));
        var handler = new Pages(metas, metas);
        using var source = new AddonStreamProvider(handler);
        var pages = new CatalogPages(source);
        var row = new CatalogRow(Films, []);
        await row.LoadAsync(pages, default);
        Assert.Equal(100, row.Titles.Count);
        await row.LoadAsync(pages, default);
        await row.LoadAsync(pages, default);
        Assert.True(row.Finished);
        Assert.Equal([0, 100], handler.Offsets);
    }

    private sealed class Pages(params string[] responses) : HttpMessageHandler
    {
        public readonly List<int> Offsets = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var segment = request.RequestUri!.Segments[^1];
            var meta = responses[Offsets.Count];
            Offsets.Add(segment.StartsWith("skip=", StringComparison.Ordinal) ? int.Parse(segment[5..^5]) : 0);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"metas\":" + meta + "}")
            });
        }
    }

    [Fact]
    public async Task OnlySearchableCatalogsReceiveQueriesAcrossManifestFormats()
    {
        using var source = new AddonStreamProvider(new SearchManifest());
        var catalogs = await source.DiscoverableCatalogsAsync(Films.Manifest, default);
        Assert.Equal(["top", "optional", "legacy", "find"], catalogs.Where(c => c.SupportsSearch).Select(c => c.Id));
        Assert.Equal(["top", "optional", "legacy"], catalogs.Where(c => !c.RequiresExtras).Select(c => c.Id));
        Assert.True(catalogs[0].SupportsSkip);
    }

    private sealed class SearchManifest : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"catalogs":[
                        {"type":"movie","id":"top","extra":[{"name":"search","isRequired":false},{"name":"skip"}]},
                        {"type":"movie","id":"optional","extra":["search"]},
                        {"type":"series","id":"legacy","extraSupported":["search"]},
                        {"type":"movie","id":"find","extraRequired":["search"]},
                        {"type":"movie","id":"genre","extra":[{"name":"search"},{"name":"genre","isRequired":true}]},
                        {"type":"movie","id":"country","extraSupported":["search"],"extraRequired":["country"]}
                    ]}
                    """)
            });
    }

    [Fact]
    public async Task EncodesExtrasAsOnePathSegmentAndPreservesConfiguration()
    {
        using var provider = new AddonStreamProvider(new Capture());
        var catalog = Assert.Single(await provider.CatalogsAsync(Films.Manifest, default));
        Assert.True(catalog.SupportsSearch && catalog.SupportsSkip);
        await provider.ReadAsync(Films with { Catalog = catalog, Offset = 42, Query = "A & B/?#" }, default);
        Assert.DoesNotContain("key", Films.ToString());
    }

    private sealed class Capture : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var manifest = uri.AbsolutePath.EndsWith("manifest.json", StringComparison.Ordinal);
            if (!manifest) Assert.Equal("/private/catalog/movie/new%3Afilms/search=A%20%26%20B%2F%3F%23&skip=42.json?key=one", uri.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(manifest ?
                    """{"catalogs":[{"type":"movie","id":"new:films","extra":[{"name":"search"},{"name":"skip"}]}]}""" :
                    """{"metas":[]}""")
            });
        }
    }

    private sealed class Deferred : ICatalogPages
    {
        public readonly List<CancellationToken> Calls = [];
        public readonly TaskCompletionSource<CatalogPage> Complete = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<CatalogPage> ReadAsync(CatalogRequest request, CancellationToken ct)
        {
            Calls.Add(ct);
            return Complete.Task;
        }
    }
}
