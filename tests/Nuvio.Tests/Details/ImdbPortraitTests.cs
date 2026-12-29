using System.Net;
using System.Text.Json;
using Nuvio.Infrastructure.Metadata;

namespace Nuvio.Tests.Details;

public sealed class ImdbPortraitTests
{
    private const string Name = "Ana-María O’Neill";
    private const string Photo = "https://m.media-amazon.com/images/M/MV5BA123@@._V1_.jpg";
    private const string Manifest = "https://v3-cinemeta.strem.io/manifest.json";

    [Fact]
    public async Task OnlyDisplayedPublicCreditsUseTheFallbackEvenWithMultipleProvidersAndCachedMetadata()
    {
        using var fixture = new MetadataFixture();
        var handler = new Handler(_ => null);
        using var client = new HttpClient(handler);
        var service = fixture.Service(portraits: new ImdbPortraits(client));
        await fixture.InstallAsync(Manifest);
        await fixture.InstallAsync("https://fixture.example/private/manifest.json");
        var fromPrivate = await service.LoadAsync(fixture.Title);
        Assert.False(fromPrivate.PublicCredits);
        await service.PortraitAsync(fromPrivate, "One", default);

        await fixture.ConnectAsync("another");
        await fixture.InstallAsync(Manifest);
        var fromPublic = await service.LoadAsync(fixture.Title);
        Assert.True(fromPublic.PublicCredits);
        Assert.True((await service.LoadAsync(fixture.Title)).PublicCredits);
        await service.PortraitAsync(fromPublic, "Unrelated", default);
        await service.PortraitAsync(fromPublic with { Data = fromPublic.Data with { Localized = true } }, "Two", default);
        var withPhoto = fromPublic.Data with { CreditProfiles = [new("two", "https://images.example/picture.jpg")] };
        await service.PortraitAsync(fromPublic with { Data = withPhoto }, "Two", default);
        fixture.Payload = null;
        var saved = await service.LoadAsync(fixture.Title, refresh: true);
        Assert.True(saved.Offline);
        await service.PortraitAsync(saved, "One", default);
        Assert.Equal(0, handler.Started);
        await service.PortraitAsync(fromPublic, "One", default);
        Assert.Equal(1, handler.Started);
    }

    [Fact]
    public void OnlyPublicCinemetaWithACanonicalTitleIdSupportsFallback()
    {
        var portraits = new ImdbPortraits();
        Assert.True(portraits.Supports(Manifest, "tt1234567"));
        Assert.True(portraits.Supports(Manifest, "tt1234567890"));
        foreach (var manifest in new[] { Manifest + "?private=x", "https://v3-cinemeta.strem.io/private/manifest.json",
            "https://v3-cinemeta.strem.io.example/manifest.json", "https://other.example/manifest.json" })
            Assert.False(portraits.Supports(manifest, "tt1234567"));
        foreach (var id in new[] { "nm1234567", "tt123456", "tt12345678901", "tt1234567/", "tt1234567?x", "tt123456７" })
            Assert.False(portraits.Supports(Manifest, id));
    }

    [Fact]
    public async Task OnlyAnExactPersonMatchCanSupplyTheSmallPortrait()
    {
        using var client = new HttpClient(new Handler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://v3.sg.media-imdb.com/suggestion/x/Ana-Mar%C3%ADa%20O%E2%80%99Neill.json",
                request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            return JsonSerializer.Serialize(new
            {
                d = new object[]
                {
                    new { id = "tt123", l = Name },
                    new { id = "nm456", l = Name + " Jr." },
                    new { id = "nm789", l = Name.ToUpperInvariant(), i = new { imageUrl = Photo } }
                }
            });
        }));
        Assert.Equal("https://m.media-amazon.com/images/M/MV5BA123@@._V1_UX240_.jpg",
            await new ImdbPortraits(client).FindAsync(Name, default));
    }

    [Theory]
    [InlineData("nm456", Photo, true)]
    [InlineData("nm123x", Photo, false)]
    [InlineData("nm123", "https://m.media-amazon.com.example/images/M/a._V1_.jpg", false)]
    [InlineData("nm123", "https://m.media-amazon.com/images/M/../a._V1_.jpg", false)]
    [InlineData("nm123", "https://m.media-amazon.com/images/M/a._V1_.jpg?token=x", false)]
    [InlineData("nm123", null, false)]
    public async Task AmbiguousNamesAndInvalidPicturesAreIgnored(string id, string? imageUrl, bool namesake)
    {
        using var client = new HttpClient(new Handler(_ => JsonSerializer.Serialize(new
        {
            d = new object[]
            {
                new { id, l = Name, i = new { imageUrl } },
                new { id = "nm999", l = namesake ? Name : "Another Person" }
            }
        })));
        Assert.Null(await new ImdbPortraits(client).FindAsync(Name, default));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{")]
    [InlineData("""{"d":[null,{},{"id":7}]}""")]
    [InlineData("""{"d":[{"id":"nm123","l":"\uD800"}]}""")]
    public async Task MissingOrInvalidResultsLeaveTheFallback(string? payload)
    {
        using var client = new HttpClient(new Handler(_ => payload));
        Assert.Null(await new ImdbPortraits(client).FindAsync(Name, default));
    }

    [Fact]
    public async Task InvalidNamesAndCancelledRequestsStayLocal()
    {
        var handler = new Handler(_ => null);
        using var client = new HttpClient(handler);
        var portraits = new ImdbPortraits(client);
        foreach (var name in new[] { "", "a?query", "a/b", "name@example.org", "a\nb", new string('x', 97) })
            Assert.Null(await portraits.FindAsync(name, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => portraits.FindAsync(Name, new(true)));
        Assert.Equal(0, handler.Started);
    }

    [Fact]
    public async Task SuccessesAreReusedAcrossCaseChangesAndFailuresCanRetry()
    {
        var attempts = 0;
        using var client = new HttpClient(new Handler(_ => ++attempts == 1 ? null :
            JsonSerializer.Serialize(new { d = new[] { new { id = "nm123", l = Name, i = new { imageUrl = Photo } } } })));
        var portraits = new ImdbPortraits(client);
        Assert.Null(await portraits.FindAsync(Name, default));
        var photo = await portraits.FindAsync(Name, default);
        Assert.NotNull(photo);
        Assert.Equal(photo, await portraits.FindAsync(Name.ToUpperInvariant(), default));
        Assert.Equal("nm123", await portraits.PersonIdAsync(Name, default));
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task TitleSpecificIdResolvesNamesakesFromTheSameSuggestionResponse()
    {
        using var fixture = new MetadataFixture();
        var handler = new Handler(_ => JsonSerializer.Serialize(new
        {
            d = new object[]
            {
                new { id = "nm1000001", l = "One" },
                new { id = "nm1000002", l = "One", i = new { imageUrl = Photo } }
            }
        }));
        using var client = new HttpClient(handler);
        var portraits = new ImdbPortraits(client);
        var service = fixture.Service(portraits: portraits);
        await fixture.InstallAsync(Manifest);
        var result = await service.LoadAsync(fixture.Title);
        Assert.Null(await service.PortraitAsync(result, "One", default));
        var data = result.Data with { CreditProfiles = [new("One", ImdbId: "nm1000002")] };
        Assert.Equal("https://m.media-amazon.com/images/M/MV5BA123@@._V1_UX240_.jpg",
            await service.PortraitAsync(result with { Data = data }, "One", default));
        Assert.Null(await portraits.FindAsync("One", "nm1000003", default));
        Assert.Null(await portraits.PersonIdAsync("One", default));
        Assert.Equal(1, handler.Started);
    }

    [Fact]
    public async Task OnlyThreeSuggestionsRunAtOnce()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Handler(_ => null, release.Task);
        using var client = new HttpClient(handler);
        var portraits = new ImdbPortraits(client);
        var tasks = new[] { "One", "Two", "Three", "Four" }.Select(name => portraits.FindAsync(name, default)).ToArray();
        Assert.Equal(3, handler.Started);
        release.SetResult();
        await Task.WhenAll(tasks);
        Assert.Equal(4, handler.Started);
    }

    private sealed class Handler(Func<HttpRequestMessage, string?> reply, Task? gate = null) : HttpMessageHandler
    {
        public int Started { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Started++;
            if (gate != null) await gate.WaitAsync(ct);
            var body = reply(request);
            return new HttpResponseMessage(body == null ? HttpStatusCode.BadGateway : HttpStatusCode.OK)
            {
                Content = new StringContent(body ?? "")
            };
        }
    }
}
