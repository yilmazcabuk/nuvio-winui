using System.Net;
using Nuvio.Application.Catalog;
using Nuvio.Domain.Accounts;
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
        source.Complete.SetResult([]);
        await pages.LoadAsync(Films, default);
        Assert.Equal(3, source.Calls.Count);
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
        public readonly TaskCompletionSource<IReadOnlyList<LibraryTitle>> Complete = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<LibraryTitle>> ReadAsync(CatalogRequest request, CancellationToken ct)
        {
            Calls.Add(ct);
            return Complete.Task;
        }
    }
}
