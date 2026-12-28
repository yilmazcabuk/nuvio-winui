using System.Net;
using Nuvio.Domain.Streams;
using Nuvio.Infrastructure.Streams;
using Nuvio.Windows.Artwork;
using Nuvio.Application.Streams;

namespace Nuvio.Tests.Catalog;

public sealed class RedirectTests
{
    [Theory]
    [InlineData("movie")]
    [InlineData("series")]
    public async Task FollowsOnePublicTopCatalogHopOnly(string type)
    {
        var path = $"/catalog/{type}/top.json";
        var cdn = "https://cinemeta-catalogs.strem.io/top" + path;
        var handler = new Redirect(cdn);
        using var adapter = new AddonStreamProvider(handler);
        var row = new AddonCatalog(type, "top", false);
        await adapter.ReadCatalogAsync("https://v3-cinemeta.strem.io", row, default);
        Assert.Equal(["https://v3-cinemeta.strem.io" + path, cdn], handler.Requests);
        foreach (var url in new[] { "https://other.test", "https://v3-cinemeta.strem.io/private",
                     "https://v3-cinemeta.strem.io/?key=private" })
        {
            handler.Requests.Clear();
            await Assert.ThrowsAsync<StreamDiscoveryException>(() => adapter.ReadCatalogAsync(url, row, default));
            Assert.Single(handler.Requests);
        }
    }

    [Theory]
    [InlineData("https://image.tmdb.org/t/p/w780/example.jpg", true)]
    [InlineData("https://image.tmdb.org/t/p/w780/example.jpg?token=secret", false)]
    [InlineData("https://image.tmdb.org.test/t/p/w780/example.jpg", false)]
    [InlineData("https://user@image.tmdb.org/t/p/w780/example.jpg", false)]
    [InlineData("http://image.tmdb.org/t/p/w780/example.jpg", false)]
    [InlineData("https://127.0.0.1/t/p/w780/example.jpg", false)]
    public void ArtworkRedirectsStayOnTheKnownPublicCdn(string destination, bool allowed)
    {
        Assert.Equal(allowed, CoverSource.IsPublicImageRedirect(new("https://episodes.metahub.space/tt111/1/1.jpg"),
            new(destination)));
        Assert.False(CoverSource.IsPublicImageRedirect(new("https://example.test/file.jpg"), new(destination)));
    }

    [Theory]
    [InlineData("https://live.metahub.space/background/medium/tt1234567/img", true)]
    [InlineData("https://live.metahub.space/background/medium/tt7654321/img", false)]
    [InlineData("https://live.metahub.space/poster/medium/tt1234567/img", false)]
    [InlineData("https://live.metahub.space/background/medium/tt1234567/img?token=value", false)]
    [InlineData("https://live.metahub.space.test/background/medium/tt1234567/img", false)]
    [InlineData("https://user@live.metahub.space/background/medium/tt1234567/img", false)]
    [InlineData("http://live.metahub.space/background/medium/tt1234567/img", false)]
    public void MetahubLiveMirrorKeepsTheExactPublicImagePath(string destination, bool allowed)
    {
        const string image = "https://images.metahub.space/background/medium/tt1234567/img";
        Assert.Equal(allowed, CoverSource.IsPublicImageRedirect(new(image), new(destination)));
        Assert.False(CoverSource.IsPublicImageRedirect(new(image + "?token=private"), new(destination)));
        Assert.False(CoverSource.IsPublicImageRedirect(new("https://images.metahub.space/private"),
            new("https://live.metahub.space/private")));
    }

    private sealed class Redirect(string url) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(Requests.Count == 1 ? new HttpResponseMessage(HttpStatusCode.TemporaryRedirect)
            {
                Headers = { Location = new Uri(url) }
            } : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"metas":[]}""") });
        }
    }
}
