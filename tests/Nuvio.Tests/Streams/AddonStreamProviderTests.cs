using System.Net;
using System.Text.Json;
using Nuvio.Application.Streams;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Tests.Streams;

public sealed class AddonStreamProviderTests
{
    private const string BaseUrl = "https://addon.test/private|config/?token=one%7Ctwo";
    private const string Manifest = "https://addon.test/private%7Cconfig/manifest.json?token=one%7Ctwo";

    [Fact]
    public async Task MovieRequestPreservesConfigAndEncodesTheIdAsOneSegment()
    {
        using var provider = new AddonStreamProvider(new MockHandler((request, _) =>
        {
            Assert.Equal("https://addon.test/private%7Cconfig/stream/movie/id%3Aa%2Fb%20%3F%23.json?token=one%7Ctwo",
                request.AbsoluteUri);
            return Json("""
                {"streams":[
                    {"name":"HD","title":"English","url":"https://CDN.test/video?signature=TOPSECRET"},
                    {"name":"duplicate","url":"https://cdn.test/video?signature=TOPSECRET"},
                    {"name":"https://cdn.test/private","description":"https://cdn.test/token","url":"http://127.0.0.1:9000/media.mp4"}
                ]}
                """);
        }));
        var service = new StreamDiscoveryService(provider);
        Assert.Equal(Manifest, service.ValidateProvider(BaseUrl));
        Assert.Equal(Manifest, service.ValidateProvider(Manifest));
        var options = await service.StreamsAsync(BaseUrl, "Movie", "id:a/b ?#");
        Assert.Equal(2, options.Count);
        Assert.Equal("HD", options[0].Name);
        Assert.Equal("English", options[0].Description);
        Assert.Equal("https://cdn.test/video?signature=TOPSECRET", options[0].Url);
        Assert.DoesNotContain("TOPSECRET", options[0].ToString());
        Assert.Equal("Direct stream", options[1].Name);
        Assert.Empty(options[1].Description);
    }

    [Fact]
    public async Task SeriesRequestRetainsOpaqueEpisodeIdsAcrossSortingAndPlayback()
    {
        using var provider = new AddonStreamProvider(new MockHandler((request, _) =>
        {
            if (request.AbsolutePath == "/addon/meta/series/show%3A1.json")
                return Json("""
                    {"meta":{"videos":[
                        {"id":"Vendor:A/B","season":"2","episode":"1","name":"New season","thumbnail":"https://cdn.test/preview?token=hidden"},
                        {"id":"first","season":1,"episode":2,"title":"First","thumbnail":"file:///private/path"},
                        {"id":"first","season":1,"episode":2,"name":"Duplicate"},
                        {"id":"missing","season":1,"episode":3,"title":"Soon","available":false},
                        {"id":"bad","season":"x","episode":2,"title":"Bad"},
                        {"season":2,"episode":3,"title":"No ID"},null
                    ]}}
                    """);
            Assert.Equal("/addon/stream/series/Vendor%3AA%2FB.json", request.AbsolutePath);
            return Json("""{"streams":[{"url":"https://cdn.test/play"}]}""");
        }));
        var service = new StreamDiscoveryService(provider);
        const string addon = "http://[::1]:6000/addon/manifest.json";
        var episodes = await service.EpisodesAsync(addon, "show:1");
        Assert.Equal(["first", "Vendor:A/B"], episodes.Select(e => e.VideoId));
        Assert.Null(episodes[0].Thumbnail);
        Assert.Equal("https://cdn.test/preview?token=hidden", episodes[1].Thumbnail);
        Assert.DoesNotContain("hidden", episodes[1].ToString());
        Assert.Equal((2, 1, "New season"), (episodes[1].Season, episodes[1].Number, episodes[1].Title));
        Assert.Single(await service.StreamsAsync(addon, "SERIES", episodes[1].VideoId));
    }

    [Theory]
    [InlineData("http://addon.test/manifest.json")]
    [InlineData("http://localhost.example.com/")]
    [InlineData("https://user:password@addon.test/")]
    [InlineData("https://@addon.test/")]
    [InlineData("https://addon.test/path#data")]
    [InlineData("https://addon.test/stream\r\nX:1")]
    [InlineData(@"https://addon.test\@localhost/")]
    [InlineData("file:///local")]
    [InlineData("magnet:?xt=test")]
    [InlineData("relative.mp4")]
    public void UnsafeProviderAndPlaybackAddressesAreRejected(string url)
    {
        using var provider = new AddonStreamProvider(new MockHandler((_, _) => throw new InvalidOperationException()));
        var error = Assert.Throws<StreamDiscoveryException>(() => provider.ValidateProvider(url));
        Assert.DoesNotContain(url, error.ToString());
        Assert.False(AddonStreamProvider.TryGetDirectUrl(url, out _));
    }

    [Fact]
    public async Task UnsupportedSourcesDoNotAppearAsDirectVideo()
    {
        using var provider = new AddonStreamProvider(new MockHandler((_, _) => Json("""
            {"streams":[
                {"url":"https://cdn.test/a","behaviorHints":{"proxyHeaders":{"request":{"Referer":"private"}}}},
                {"url":"https://cdn.test/b","headers":{"Authorization":"token"}},
                {"url":"https://cdn.test/c","infoHash":"fake"},
                {"url":"https://cdn.test/d","behaviorHints":{"notWebReady":true}},
                {"url":"https://cdn.test/e","clientResolve":{}},
                {"url":"https://cdn.test/f.torrent?download=1"},
                {"url":"https://cdn.test/g|User-Agent=custom"},
                {"url":"https://cdn.test/h","behaviorHints":{"clearKeys":{}}},
                {"url":"https://cdn.test/i","type":"torrent"},
                {"externalUrl":"https://example.org/"},{"ytId":"abc"},null
            ]}
            """)));
        Assert.Empty(await new StreamDiscoveryService(provider).StreamsAsync(Manifest, "movie", "tt1"));
    }

    [Fact]
    public async Task FailedCatalogDoesNotDiscardItsSuccessfulSibling()
    {
        using var provider = new AddonStreamProvider(new MockHandler((request, _) => request.AbsolutePath switch
        {
            "/manifest.json" => Json("""
                {"catalogs":[{"id":"films","type":"movie"},{"id":"tv","type":"series"}]}
                """),
            "/catalog/movie/films.json" => Json("""{"metas":[{"id":"m","name":"Movie"}]}"""),
            _ => Json("{")
        }));
        var service = new StreamDiscoveryService(provider);
        Assert.Equal("m", Assert.Single(await service.CatalogAsync("https://example.test")).ContentId);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"error":"private configuration","resources":["stream"]}""")]
    [InlineData("""{"catalogs":[]}""")]
    [InlineData("""{"catalogs":[{"type":"movie","id":"find","extraRequired":["search"]}]}""")]
    [InlineData("""{"resources":["meta","catalog"]}""")]
    [InlineData("""{"resources":["subtitles"],"types":["radio"]}""")]
    [InlineData("""{"resources":[{"name":"subtitle","types":["music"]}],"types":["movie"]}""")]
    [InlineData("""{"resources":["subtitles"],"idPrefixes":[false,null]}""")]
    [InlineData("""{"resources":["stream"],"types":["radio"]}""")]
    [InlineData("""{"resources":[{"name":"stream","types":["music"]}],"types":["movie"]}""")]
    public async Task UnusableManifestCannotPassAsStreamOnly(string body)
    {
        using var provider = new AddonStreamProvider(new MockHandler((_, _) => Json(body)));
        var error = await Assert.ThrowsAsync<StreamDiscoveryException>(() =>
            new StreamDiscoveryService(provider).CatalogAsync(Manifest));
        Assert.DoesNotContain("private", error.ToString());
    }

    [Theory]
    [InlineData("""{"resources":["stream"]}""")]
    [InlineData("""{"catalogs":[],"resources":["stream"],"types":["movie"]}""")]
    [InlineData("""{"resources":[{"name":"stream","types":["series"]}]}""")]
    [InlineData("""{"resources":[{"name":"stream"}],"types":["series"]}""")]
    public async Task StreamOnlyManifestCanProvidePlaybackForSavedTitles(string body)
    {
        using var provider = new AddonStreamProvider(new MockHandler((request, _) =>
        {
            Assert.Equal(Manifest, request.AbsoluteUri);
            return Json(body);
        }));
        Assert.Empty(await new StreamDiscoveryService(provider).CatalogAsync(Manifest));
    }

    [Theory]
    [InlineData("""{"resources":["subtitles"]}""")]
    [InlineData("""{"resources":["SUBTITLE"],"types":[],"idPrefixes":[]}""")]
    [InlineData("""{"resources":[{"name":"subtitles"}],"catalogs":[]}""")]
    public async Task SubtitleOnlyManifestCanServeMoviesAndEpisodesWithoutCatalogs(string body)
    {
        using var provider = new AddonStreamProvider(new MockHandler((request, _) =>
        {
            Assert.Equal(Manifest, request.AbsoluteUri);
            return Json(body);
        }));
        var service = new StreamDiscoveryService(provider);
        Assert.Empty(await service.CatalogAsync(BaseUrl));
        var capabilities = await service.SubtitleCapabilitiesAsync(BaseUrl, default);
        Assert.True(capabilities.SubtitleOnly);
        Assert.True(capabilities.Matches("movie", "tt1"));
        Assert.True(capabilities.Matches("series", "tmdb:1:1:2"));
        Assert.False(capabilities.Matches("radio", "tt1"));
    }

    [Fact]
    public async Task SubtitleRestrictionsUseEachResourcesOwnTypeAndPrefixTogether()
    {
        using var provider = new AddonStreamProvider(new MockHandler((_, _) => Json("""
            {"types":["movie"],"idPrefixes":["tt"],"resources":["stream","subtitles",
                {"name":"subtitle","types":["TV"],"idPrefixes":["tmdb:","other:"]},
                {"name":"subtitles","idPrefixes":["film:"]}]}
            """)));
        var capabilities = await new StreamDiscoveryService(provider).SubtitleCapabilitiesAsync(Manifest, default);
        Assert.False(capabilities.SubtitleOnly);
        Assert.True(capabilities.Matches("movie", "tt1"));
        Assert.True(capabilities.Matches("Movie", "film:123"));
        Assert.True(capabilities.Matches("series", "tmdb:1:2:3"));
        Assert.True(capabilities.Matches("tv", "other:1:2:3"));
        Assert.False(capabilities.Matches("movie", "TT1"));
        Assert.False(capabilities.Matches("movie", "tmdb:1"));
        Assert.False(capabilities.Matches("series", "tt1:2:3"));
        Assert.False(capabilities.Matches("series", "film:1:2:3"));
    }

    [Fact]
    public async Task EmptyObjectRestrictionsInheritDefaultsAndUnsupportedResourcesStayUnavailable()
    {
        using var provider = new AddonStreamProvider(new MockHandler((_, _) => Json("""
            {"types":["series"], "idPrefixes":["tt"], "resources":[
                {"name":"subtitles","types":[],"idPrefixes":[]},
                {"name":"subtitle","types":["movie"],"idPrefixes":"unsupported"}]}
            """)));
        var capabilities = await new StreamDiscoveryService(provider).SubtitleCapabilitiesAsync(Manifest, default);
        Assert.Single(capabilities.Resources);
        Assert.True(capabilities.Matches("TV", "tt1:1:2"));
        Assert.False(capabilities.Matches("series", "tmdb:1:1:2"));
        Assert.False(capabilities.Matches("movie", "tt1"));
    }

    [Fact]
    public async Task CatalogReadsOnlyTheFirstEligiblePageOfEachTypeInParallel()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        using var provider = new AddonStreamProvider(new MockHandler(async (request, _) =>
        {
            Interlocked.Increment(ref requests);
            Assert.Equal("?token=one%7Ctwo", request.Query);
            switch (request.AbsolutePath)
            {
                case "/private%7Cconfig/manifest.json":
                    return await Json("""
                        {"catalogs":[
                            {"id":"requires-search","type":"movie","extra":[{"name":"search","isRequired":true}]},
                            {"id":"bad","type":"series","extraRequired":["genre"]},
                            {"id":"films:en","type":" Movie ","extra":[{"name":"genre","isRequired":false}]},
                            {"id":"more","type":"movie"},{"id":"shows","type":"series"},{"id":"radio","type":"radio"}
                        ]}
                        """);
                case "/private%7Cconfig/catalog/movie/films%3Aen.json":
                    await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
                    return await Json("""
                        {"metas":[{"id":"shared","type":" MOVIE ","name":"Film","genres":["Drama"],"language":"ces","country":"Japan",
                            "releaseInfo":"2025","runtime":"90 min","imdbRating":"8.1","poster":"https://art.test/film.jpg",
                            "addonBaseUrl":"https://provider.test/private","streams":[{"url":"https://cdn.test/private"}]},
                            {"id":"shared","name":"Duplicate"}]}
                        """);
                case "/private%7Cconfig/catalog/series/shows.json":
                    started.SetResult();
                    return await Json("""{"metas":[{"id":"shared","type":"series","name":"Series","country":"Japan"}]}""");
                default: throw new Xunit.Sdk.XunitException("An unexpected catalog was requested.");
            }
        }));
        var items = await new StreamDiscoveryService(provider).CatalogAsync(BaseUrl);
        Assert.Equal(3, requests);
        Assert.Equal(["Film", "Series"], items.Select(t => t.Name));
        Assert.Equal("shared", items[0].ContentId);
        Assert.Equal("movie", items[0].ContentType);
        Assert.Equal(8.1f, items[0].ImdbRating);
        Assert.Equal("1h 30m", items[0].Runtime);
        Assert.Equal("cs", items[0].OriginalLanguage);
        Assert.Equal("ja", items[1].OriginalLanguage);
        Assert.Equal("https://art.test/film.jpg", items[0].Poster);
        Assert.Null(items[0].AddonBaseUrl);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(items));
    }

    [Fact]
    public async Task CatalogPreviewsKeepValidatedLogoStatusAndYearRanges()
    {
        const string page = """
            {"metas":[
                {"id":"one","name":"Show","logo":"https://art.test/title.png","status":" Ended ",
                 "releaseInfo":"2016–2025","year":2016,"runtime":65,"imdbRating":8.6},
                {"id":"two","name":"Other","logo":"file:///private.png","status":"https://private.test","year":2026},
                {"id":"three","name":"Third","logo":"https://abc@art.test/test.png","year":12,"imdbRating":0}
            ]}
            """;
        using var provider = new AddonStreamProvider(new MockHandler((_, _) => Json(page)));
        var titles = await provider.ReadCatalogAsync(Manifest, new("series", "top", false), default);
        Assert.Equal("https://art.test/title.png", titles[0].Logo);
        Assert.Equal("Ended", titles[0].Status);
        Assert.Equal("2016–2025", titles[0].ReleaseInfo);
        Assert.Equal("1h 5m", titles[0].Runtime);
        Assert.Equal(8.6f, titles[0].ImdbRating);
        Assert.Equal("2026", titles[1].ReleaseInfo);
        Assert.Null(titles[1].Logo);
        Assert.Null(titles[1].Status);
        Assert.Null(titles[2].Logo);
        Assert.Null(titles[2].ReleaseInfo);
        Assert.Null(titles[2].ImdbRating);
    }

    [Fact]
    public async Task CatalogUsesItsOwnBannerBeforeGenericBackgroundArt()
    {
        const string page = """
            {"metas":[
                {"id":"one","name":"First","releaseInfo":2025,"banner":"https://art.test/banner.jpg",
                 "background":"https://art.test/back.jpg"},
                {"id":"two","name":"Second","banner":"file:///private.jpg","background":"https://art.test/back.jpg"}
            ]}
            """;
        using var provider = new AddonStreamProvider(new MockHandler((_, _) => Json(page)));
        var titles = await provider.ReadCatalogAsync(Manifest, new("movie", "top", false), default);
        Assert.Equal("2025", titles[0].ReleaseInfo);
        Assert.Equal("https://art.test/banner.jpg", titles[0].Background);
        Assert.Equal("https://art.test/back.jpg", titles[1].Background);
    }

    [Fact]
    public async Task CatalogUsesValidatedLandscapePostersWhenBackgroundIsUnavailable()
    {
        const string page = """
            {"metas":[
                {"id":"one","name":"Film","background":"https://art.test/back.jpg","landscapePoster":"https://art.test/wide.jpg"},
                {"id":"two","name":"Series","background":" ","landscapePoster":"https://art.test/wide.jpg"},
                {"id":"three","name":"Short","landscapePoster":"file:///C:/private.jpg"}
            ]}
            """;
        using var provider = new AddonStreamProvider(new MockHandler((_, _) => Json(page)));
        var titles = await provider.ReadCatalogAsync(Manifest, new("movie", "top", false), default);
        Assert.Equal(["https://art.test/back.jpg", "https://art.test/wide.jpg", null],
            titles.Select(t => t.Background));
    }

    [Fact]
    public async Task LargeCatalogPagesAreBounded()
    {
        var page = JsonSerializer.Serialize(new
        {
            metas = Enumerable.Range(1, 150).Select(i => new { id = i.ToString(), name = "Film" })
        });
        using var provider = new AddonStreamProvider(new MockHandler((request, _) =>
            Json(request.AbsolutePath.EndsWith("/manifest.json")
                ? """{"catalogs":[{"type":"movie","id":"one"}]}""" : page)));
        Assert.Equal(100, (await new StreamDiscoveryService(provider).CatalogAsync(Manifest)).Count);
    }

    [Theory]
    [InlineData("redirect")]
    [InlineData("invalid-json")]
    [InlineData("wrong-shape")]
    [InlineData("too-large")]
    [InlineData("transport")]
    [InlineData("timeout")]
    public async Task ErrorsNeverExposeProviderSecrets(string issue)
    {
        var calls = 0;
        using var provider = new AddonStreamProvider(new MockHandler((_, _) =>
        {
            calls++;
            return issue switch
            {
                "redirect" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    Headers = { Location = new Uri("https://other.test/private") }
                }),
                "invalid-json" => Json(Manifest),
                "wrong-shape" => Json("""{"streams":"private"}"""),
                "too-large" => Json(new string(' ', 2 * 1024 * 1024) + """{"streams":[]}"""),
                "transport" => throw new HttpRequestException(Manifest),
                _ => throw new TaskCanceledException(Manifest)
            };
        }));
        var error = await Assert.ThrowsAsync<StreamDiscoveryException>(() =>
            new StreamDiscoveryService(provider).StreamsAsync(Manifest, "movie", "tt1"));
        Assert.Equal(1, calls);
        Assert.DoesNotContain("private", error.ToString());
        Assert.DoesNotContain("token=", error.ToString());
        Assert.Null(error.InnerException);
    }

    [Fact]
    public async Task CancelingAnActiveRequestStopsTransport()
    {
        using var source = new CancellationTokenSource();
        using var provider = new AddonStreamProvider(new MockHandler(async (_, ct) =>
        {
            source.Cancel();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        }));
        var service = new StreamDiscoveryService(provider);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.EpisodesAsync(BaseUrl, "tt1", source.Token).WaitAsync(TimeSpan.FromSeconds(3)));
    }

    private static Task<HttpResponseMessage> Json(string body) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });

    private sealed class MockHandler(Func<Uri, CancellationToken, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Headers.Authorization);
            return handle(request.RequestUri!, ct);
        }
    }
}
