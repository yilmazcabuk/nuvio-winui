using System.Net;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;
using Nuvio.Infrastructure.Metadata;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Tests.Details;

public sealed class TmdbFilmographyTests
{
    [Fact]
    public async Task StructuredCreditsKeepValidatedPersonIdsThroughEnrichmentAndCaching()
    {
        using var fixture = new MetadataFixture();
        await fixture.ConnectAsync();
        fixture.Payload = """
            {"meta":{"name":"Film","cast":["Lee","Ana"],"app_extras":{
              "cast":[{"name":"lee","tmdbId":"15","imdb_id":"nm0123456","character":"Jo"},
                      {"name":"Ana","tmdb_id":16},{"name":"Bad","tmdbId":-4,"imdbId":"nm1234567/extra"},
                      {"name":"Zero","tmdb_id":0,"imdb_id":"nm123456７"}],
              "directors":[{"name":"Alex","imdbId":"nm1234567890"}]}}}
            """;
        var film = fixture.Title with { ContentType = "movie", ContentId = "tmdb:10" };
        var provider = await fixture.Service().LoadAsync(film);
        Assert.Equal([
            new CreditProfile("Lee", Character: "Jo", TmdbId: 15, ImdbId: "nm0123456"),
            new CreditProfile("Ana", TmdbId: 16),
            new CreditProfile("Alex", ImdbId: "nm1234567890")
        ], provider.Data.CreditProfiles);

        fixture.Tmdb = _ => """
            {"id":10,"credits":{"cast":[{"name":"Lee","profile_path":"/lee.jpg"},{"name":"Ana","id":18}],
                "crew":[{"job":"Director","name":"Alex","id":22}]}}
            """;
        var translated = await fixture.Service("fr").LoadAsync(film);
        Assert.Equal([
            new CreditProfile("Lee", "https://image.tmdb.org/t/p/w185/lee.jpg", "Jo", 15, "nm0123456"),
            new CreditProfile("Ana", TmdbId: 18),
            new CreditProfile("Alex", TmdbId: 22, ImdbId: "nm1234567890")
        ], translated.Data.CreditProfiles);
        fixture.Tmdb = _ => null;
        var cached = await fixture.Service("fr").LoadAsync(film);
        Assert.Equal(translated.Data.CreditProfiles, cached.Data.CreditProfiles);
    }

    [Fact]
    public async Task CreatorAndActorIdsDoNotRequireProfileImages()
    {
        using var fixture = new MetadataFixture();
        fixture.Tmdb = _ => """
            {"id":45,"created_by":[{"name":"O&#39;Neil","id":7}],
             "credits":{"cast":[{"name":"D&apos;Angelo","character":"Mo &amp; Jo","id":9},{"name":"Extra","id":0}]}}
            """;
        var show = fixture.Title with { ContentId = "tmdb:45" };
        var translated = await fixture.Service("en").LoadAsync(show);
        Assert.Equal([new CreditProfile("D'Angelo", Character: "Mo & Jo", TmdbId: 9), new CreditProfile("O'Neil", TmdbId: 7)],
            translated.Data.CreditProfiles);
    }

    [Fact]
    public async Task CombinedCreditsKeepMovieAndSeriesCharactersOnlyForCastAndIgnoreMalformedRows()
    {
        using var addons = new AddonStreamProvider();
        using var client = new HttpClient(new Handler(path =>
        {
            Assert.Equal("/3/person/38/combined_credits?language=fr-FR", path);
            return """
                {"id":38,"cast":[{"id":7,"media_type":"movie","title":"Film","release_date":"2025-04-01",
                      "poster_path":"/poster.jpg","backdrop_path":"/backdrop.jpg","overview":"Plot","character":"  Ana "},
                    {"id":7,"media_type":"tv","original_name":"Série","first_air_date":"2022-11-05",
                      "poster_path":"/../bad.jpg","character":"Jules","episode_count":3},
                    {"id":7,"media_type":"tv","name":"Série","character":"Renée O&apos;Neil","episode_count":1},
                    {"id":0,"media_type":"movie","title":"Zero"},{"id":5,"media_type":"person","name":"Wrong"},
                    {"id":6,"media_type":"movie","title":"\uD800"},null],
                 "crew":[{"id":7,"media_type":"movie","title":"Film","job":"Director","character":"Ignored"}]}
                """;
        }));
        var provider = new MetadataProvider(addons, client, "test-token", "fr-FR");
        var credits = await provider.FilmographyAsync(38, default);
        Assert.NotNull(credits);
        Assert.Equal(["Ana", "Jules", "Renée O'Neil", null], credits.Select(credit => credit.Character));
        var film = credits[0].Title;
        Assert.Equal("movie", film.ContentType);
        Assert.Equal("tmdb:7", film.ContentId);
        Assert.Equal("2025", film.ReleaseInfo);
        Assert.Equal("https://image.tmdb.org/t/p/w500/poster.jpg", film.Poster);
        Assert.Equal("https://image.tmdb.org/t/p/original/backdrop.jpg", film.Background);
        Assert.Equal("Plot", film.Description);
        var series = credits[1].Title;
        Assert.Equal("series", series.ContentType);
        Assert.Equal("tmdb:7", series.ContentId);
        Assert.Equal("Série", series.Name);
        Assert.Equal("2022", series.ReleaseInfo);
        Assert.Null(series.Poster);
        Assert.Equal(series.CatalogKey(), credits[2].Title.CatalogKey());
        Assert.Equal(film.CatalogKey(), credits[3].Title.CatalogKey());
    }

    [Fact]
    public async Task EmptyCreditsDifferFromUnavailableMismatchedOrCancelledRequests()
    {
        using var addons = new AddonStreamProvider();
        using var client = new HttpClient(new Handler(path => path switch
        {
            "/3/person/1/combined_credits?language=en" => """{"id":1,"cast":[],"crew":[]}""",
            "/3/person/2/combined_credits?language=en" => """{"id":1,"cast":[]}""",
            "/3/person/3/combined_credits?language=en" => """{"id":3}""",
            "/3/person/4/combined_credits?language=en" => null,
            _ => throw new InvalidOperationException()
        }));
        var provider = new MetadataProvider(addons, client, "test-token", "en");
        Assert.Empty((await provider.FilmographyAsync(1, default))!);
        foreach (var id in new[] { -1, 0, 2, 3, 4 }) Assert.Null(await provider.FilmographyAsync(id, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.FilmographyAsync(5, new(true)));
        var disabled = new MetadataProvider(addons, client, "", "en");
        Assert.Null(await disabled.FilmographyAsync(5, default));
        Assert.Null(await disabled.ExternalImdbIdAsync(new("tmdb:7", "movie", "Film"), default));
    }

    [Fact]
    public async Task ExternalLookupOnlyTrustsTheSelectedTitleAndCanonicalImdbIds()
    {
        using var addons = new AddonStreamProvider();
        using var client = new HttpClient(new Handler(path => path switch
        {
            "/3/movie/7/external_ids" => """{"id":7,"imdb_id":"tt1234567"}""",
            "/3/tv/7/external_ids" => """{"id":7,"imdb_id":"tt7654321"}""",
            "/3/movie/8/external_ids" => """{"id":9,"imdb_id":"tt1234567"}""",
            "/3/movie/9/external_ids" => """{"id":9,"imdb_id":"tt1234567?token=private"}""",
            "/3/movie/10/external_ids" => """{"id":10,"imdb_id":"tt123456７"}""",
            _ => throw new InvalidOperationException()
        }));
        var provider = new MetadataProvider(addons, client, "test-token", "en");
        var film = new LibraryTitle("tmdb:7", "movie", "Film");
        Assert.Equal("tt1234567", await provider.ExternalImdbIdAsync(film, default));
        Assert.Equal("tt7654321", await provider.ExternalImdbIdAsync(film with { ContentType = "series" }, default));
        Assert.Null(await provider.ExternalImdbIdAsync(film with { ContentType = "channel" }, default));
        foreach (var id in new[] { "tmdb:8", "tmdb:9", "tmdb:10", "tmdb:0", "tmdb:7/private", "tmdb:7\0", "tt1234567" })
            Assert.Null(await provider.ExternalImdbIdAsync(film with { ContentId = id }, default));
    }

    private sealed class Handler(Func<string, string?> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://api.themoviedb.org", request.RequestUri!.GetLeftPart(UriPartial.Authority));
            Assert.Equal("Bearer test-token", request.Headers.Authorization?.ToString());
            var body = respond(request.RequestUri.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(body == null ? HttpStatusCode.BadGateway : HttpStatusCode.OK)
            {
                Content = new StringContent(body ?? "")
            });
        }
    }
}
