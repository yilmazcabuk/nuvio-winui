using System.Globalization;
using System.Net;
using System.Text.Json;
using Nuvio.Application.Details;
using Nuvio.Domain.Metadata;
using Nuvio.Infrastructure.Metadata;

namespace Nuvio.Tests.Details;

public sealed class WikidataFilmographyTests
{
    private static readonly HashSet<string> Requested = new(StringComparer.OrdinalIgnoreCase)
        { "Maya", "Noah", "Sam", "Bad ID", "Q523", "Jo", "Lee", "Jules" };

    private static object Score(string score, string path = "m/film", string? date = null, string work = "Q1",
        string id = "tt1234567") => new
    {
        id = new { value = id }, work = new { value = work }, path = new { value = path },
        score = new { value = score }, date = new { value = date }
    };

    private static string Scores(params object[] bindings) => JsonSerializer.Serialize(new { results = new { bindings } });

    [Fact]
    public async Task HomeAndDetailsShareOnlyTheMatchingPublicTitlesScore()
    {
        using var fixture = new MetadataFixture();
        int calls = 0;
        using var client = new HttpClient(new Handler(_ =>
        {
            calls++;
            return Scores(Score("79%", "tv/series"));
        }));
        var service = fixture.Service(portraits: new ImdbPortraits(client), tomatoes: new WikidataFilmography(client));
        await fixture.InstallAsync("https://v3-cinemeta.strem.io/manifest.json");
        Assert.True(service.CanLoadTomatometer(fixture.Title));
        var result = await service.LoadAsync(fixture.Title);
        Assert.Null(await service.TomatometerAsync(result with { PublicCredits = false }, default));
        Assert.Null(await service.TomatometerAsync(result with { Data = result.Data with { ImdbId = "tt9999999" } }, default));
        Assert.Equal(0, calls);
        var expected = new Tomatometer(79, "tv/series", null);
        Assert.Equal(expected, await service.TomatometerAsync(result, default));
        Assert.Equal(expected, await service.TomatometerAsync(await service.LoadForDisplayAsync(fixture.Title, default), default));
        Assert.Equal(1, calls);
        fixture.Now = fixture.Now.AddDays(2);
        Assert.Equal(expected, await service.TomatometerAsync(result with { Offline = true }, default));
        Assert.Equal(1, calls);
        Assert.Equal(expected, await service.TomatometerAsync(result, default));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task TomatometerSelectsTheNewestCriticsPercentageForTheExactTitleAndType()
    {
        using var client = new HttpClient(new Handler(query =>
        {
            Assert.Contains("VALUES ?id { \"tt1234567\" }", query);
            Assert.Contains("wdt:P345 ?id ; wdt:P1258 ?path ; p:P444", query);
            Assert.Contains("pq:P447 wd:Q105584 ; pq:P459 wd:Q108403393 ; a wikibase:BestRank", query);
            Assert.Contains("pq:P585 ?date", query);
            return Scores(Score("17%"), Score("41%", date: "2024-04-02T00:00:00Z"),
                Score("0%", date: "2025-01-03T00:00:00Z"), Score("100%", "tv/series_2-a"),
                Score("32%", id: "tt12345678"), Score("8/10"), Score("101%"));
        }));
        var source = new WikidataFilmography(client);
        Assert.Equal(new Tomatometer(0, "m/film", new DateOnly(2025, 1, 3)),
            await source.FindTomatometerAsync("tt1234567", "movie", default));
        Assert.Equal(new Tomatometer(100, "tv/series_2-a", null),
            await source.FindTomatometerAsync("tt1234567", "series", default));
    }

    [Fact]
    public async Task AmbiguousScoresAndUnsafePathsCannotProduceABadge()
    {
        foreach (var payload in new[]
        {
            Scores(Score("72%"), Score("73%")), Scores(Score("72%"), Score("72%", work: "Q2")),
            Scores(Score("72%"), Score("72%", "m/other")),
            Scores(Score("59%", "m/"), Score("59%", "m/../slug"), Score("59%", "m/slug?x=1"),
                Score("59%", "m/film/season"), Score("59%", "m/film%2E"), Score("59%", "https://example.test")),
            Scores(Score("5.0%"), Score("95"), Score("1000%"), Score("-1%"), Score("75%", date: "bad"))
        })
        {
            using var client = new HttpClient(new Handler(_ => payload));
            Assert.Null(await new WikidataFilmography(client).FindTomatometerAsync("tt1234567", "movie", default));
        }
    }

    [Fact]
    public async Task CreditedMoviesAndSeriesUseOnlyValidCatalogIdsAndFixedArtworkHosts()
    {
        const string payload = """
            {"results":{"bindings":[
              {"id":{"value":"tt1234567"},"type":{"value":"movie"},"workLabel":{"value":" Film "},"year":{"value":"2022"}},
              {"id":{"value":"tt23456789"},"type":{"value":"series"},"workLabel":{"value":"Q123"},"fallback":{"value":"Série"},"year":{"value":"bad"}},
              {"id":{"value":"tt1111111"},"type":{"value":"episode"},"workLabel":{"value":"Not a series"}},
              {"id":{"value":"tt1111111/path"},"type":{"value":"movie"},"workLabel":{"value":"Unsafe ID"}},
              {"id":{"value":"tt1111111"},"type":{"value":"movie"},"workLabel":{"value":"Q1234"}},
              {"id":{"value":"tt1111111"},"type":{"value":"movie"},"workLabel":{"value":"https://invalid.test"}},
              null, {}, {"id":false}
            ]}}
            """;
        using var client = new HttpClient(new Handler(query =>
        {
            Assert.Contains("?person wdt:P345 \"nm0001993\"", query);
            Assert.Contains("wdt:P161", query);
            Assert.Contains("wdt:P57", query);
            return payload;
        }));
        var titles = await new WikidataFilmography(client).FindAsync("nm0001993", default);
        Assert.NotNull(titles);
        Assert.Collection(titles, credit =>
        {
            Assert.Null(credit.Character);
            var movie = credit.Title;
            Assert.Equal(("tt1234567", "movie", "Film", "2022"), (movie.ContentId, movie.ContentType, movie.Name, movie.ReleaseInfo));
            Assert.Equal("https://images.metahub.space/poster/medium/tt1234567/img", movie.Poster);
            Assert.Equal("https://images.metahub.space/background/large/tt1234567/img", movie.Background);
        }, credit =>
        {
            var series = credit.Title;
            Assert.Equal(("tt23456789", "series", "Série"), (series.ContentId, series.ContentType, series.Name));
            Assert.Null(series.ReleaseInfo);
        });
    }

    [Fact]
    public async Task OneQueryKeepsCrewAndReturnsEveryDistinctPerformanceForTheRequestedPerson()
    {
        const string payload = """
            {"results":{"bindings":[
              {"id":{"value":"tt1234567"},"type":{"value":"movie"},"workLabel":{"value":"Film"}},
              {"id":{"value":"tt1234567"},"type":{"value":"movie"},"workLabel":{"value":"Film"},"acting":{"value":"1"},"characterLabel":{"value":" Ada "},"characterName":{"value":"Fallback"}},
              {"id":{"value":"tt1234567"},"type":{"value":"movie"},"workLabel":{"value":"Film"},"acting":{"value":"1"},"characterLabel":{"value":"Q123"},"characterName":{"value":"Bea"}},
              {"id":{"value":"tt14792896"},"type":{"value":"series"},"workLabel":{"value":"Liaison"},"acting":{"value":"1"},"characterName":{"value":"Gabriel Delage"}},
              {"id":{"value":"tt2345678"},"type":{"value":"movie"},"workLabel":{"value":"Directed"},"acting":{"value":"0"},"characterLabel":{"value":"Wrong actor"}}
            ]}}
            """;
        var calls = 0;
        using var client = new HttpClient(new Handler(query =>
        {
            calls++;
            Assert.Contains("?person wdt:P345 \"nm0001993\"", query);
            Assert.Contains("(p:P161 ps:P161) (p:P725 ps:P725)", query);
            Assert.Contains("?work ?statement ?performance", query);
            Assert.Contains("?performance ?actor ?person", query);
            Assert.Contains("?performance pq:P453 ?character", query);
            Assert.Contains("?performance pq:P4633 ?characterName", query);
            Assert.Contains("?personArticle schema:about ?person", query);
            Assert.Contains("?workArticle schema:about ?work", query);
            Assert.Contains("?role IN (wdt:P161, wdt:P725)", query);
            return payload;
        }));
        var credits = await new WikidataFilmography(client).FindAsync("nm0001993", default);
        Assert.Equal(1, calls);
        Assert.NotNull(credits);
        Assert.Equal([null, "Ada", "Bea", "Gabriel Delage", null], credits.Select(c => c.Character));
        Assert.Equal(["Film", "Film", "Film", "Liaison", "Directed"], credits.Select(c => c.Title.Name));
    }

    [Fact]
    public async Task AnActorArticleFillsOnlyMissingActingRolesWithAnExactWorkLink()
    {
        const string payload = """
            {"results":{"bindings":[
              {"id":{"value":"tt1111111"},"type":{"value":"movie"},"workLabel":{"value":"Translated"},"acting":{"value":"1"},
               "personArticle":{"value":"https://en.wikipedia.org/wiki/Actor"},"performances":{"value":"https://en.wikipedia.org/wiki/The_Film"},
               "workArticle":{"value":"https://en.wikipedia.org/wiki/Name_%28film%29"}},
              {"id":{"value":"tt2222222"},"type":{"value":"movie"},"workLabel":{"value":"Name"},"acting":{"value":"0"},
               "workArticle":{"value":"https://en.wikipedia.org/wiki/Crew"}},
              {"id":{"value":"tt3333333"},"type":{"value":"series"},"workLabel":{"value":"Name"},"acting":{"value":"1"},
               "workArticle":{"value":"https://en.wikipedia.org/wiki/Name_(series)"}},
              {"id":{"value":"tt4444444"},"type":{"value":"movie"},"workLabel":{"value":"Other"},"acting":{"value":"1"},
               "workArticle":{"value":"https://en.wikipedia.org/wiki/Other"},"characterName":{"value":"Original"}}
            ]}}
            """;
        const string source = """
            == Film ==
            === As an actor ===
            {| class="wikitable"
            ! Year !! Title !! Role(s)
            |-
            | 2000 || ''[[Name (film)|Name]]'' || Anna
            |-
            | 2001 || ''[[Crew]]'' || Wrong
            |-
            | 2002 || ''[[Other]]'' || Alternate
            |}
            """;
        using var client = new HttpClient(new Handler(_ => payload, source));
        var credits = await new WikidataFilmography(client).FindAsync("nm0001993", default);
        Assert.NotNull(credits);
        Assert.Equal(["Anna", null, null, "Original"], credits.Select(c => c.Character));
        Assert.Equal([42L, null, null, null], credits.Select(c => c.WikipediaPageId));
    }

    [Fact]
    public async Task TmdbPersonUsesItsOwnPropertyAndTheUiLanguageWithEnglishFallback()
    {
        var original = CultureInfo.CurrentUICulture;
        using var client = new HttpClient(new Handler(query =>
        {
            Assert.Contains("?person wdt:P4985 \"1925\"", query);
            Assert.Contains("wikibase:language \"fr,en\"", query);
            return """{"results":{"bindings":[]}}""";
        }));
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
            var titles = await new WikidataFilmography(client).FindByTmdbIdAsync(1925, default);
            Assert.NotNull(titles);
            Assert.Empty(titles);
        }
        finally { CultureInfo.CurrentUICulture = original; }
    }

    [Fact]
    public async Task CharactersKeepUniqueIdsEvenWithoutUsableRolesAndSkipNamesakes()
    {
        const string payload = """
            {"results":{"bindings":[
              {"who":{"value":"nm1234567"},"name":{"value":" Maya "},"characterLabel":{"value":"Pilot"},"role":{"value":"Fallback"}},
              {"who":{"value":"nm1234567"},"name":{"value":"Maya"},"characterLabel":{"value":"Pilot"}},
              {"who":{"value":"nm23456789"},"name":{"value":"Noah"},"characterLabel":{"value":"Q123"},"role":{"value":" Chief "}},
              {"who":{"value":"nm3456789"},"name":{"value":"Sam"},"role":{"value":"Nurse"}},
              {"who":{"value":"nm4567890"},"name":{"value":"SAM"}},
              {"who":{"value":"tt1234567"},"name":{"value":"Bad ID"},"role":{"value":"Mayor"}},
              {"who":{"value":"nm5678901"},"name":{"value":"Q523"},"role":{"value":"Mayor"}},
              {"who":{"value":"nm5678901"},"name":{"value":" "},"role":{"value":"Mayor"}},
              {"who":{"value":"nm6789012"},"name":{"value":"Jo"},"role":{"value":"Q555"}},
              {"who":{"value":"nm7890123"},"name":{"value":"Lee"},"characterLabel":{"value":"https://invalid.test"}},
              null, {"name":42}
            ]}}
            """;
        using var client = new HttpClient(new Handler(query =>
        {
            Assert.Contains("?work wdt:P345 \"tt0816692\"", query);
            Assert.Contains("pq:P453", query);
            Assert.Contains("pq:P4633", query);
            return payload;
        }));
        var people = await new WikidataFilmography(client).CharactersAsync("tt0816692", Requested, default);
        Assert.Equal([
            new CreditProfile("Maya", Character: "Pilot", ImdbId: "nm1234567"),
            new CreditProfile("Noah", Character: "Chief", ImdbId: "nm23456789"),
            new CreditProfile("Jo", ImdbId: "nm6789012"),
            new CreditProfile("Lee", ImdbId: "nm7890123")
        ], people.People);
        Assert.Null(people.WikipediaPageId);
    }

    private const string PartialCredits = """
        {"results":{"bindings":[
          {"who":{"value":"nm1234567"},"name":{"value":"Maya"},"role":{"value":"Pilot"},"article":{"value":"https://en.wikipedia.org/wiki/The_Film"}},
          {"who":{"value":"nm2345678"},"name":{"value":"Noah"}},
          {"who":{"value":"nm3456789"},"name":{"value":"Sam"},"role":{"value":"Cook"}},
          {"who":{"value":"nm4567890"},"name":{"value":"SAM"}},
          {"who":{"value":"nm5678901"},"name":{"value":"Lee"}}
        ]}}
        """;

    [Fact]
    public async Task AnArticleCanFillMissingRolesWithoutOverwritingIdsOrRevivingAmbiguousNames()
    {
        const string source = """
            == Cast ==
            * Maya as Co-pilot
            * NOAH as [[The Captain]]
            * Sam as Cook
            * Lee as Nurse
            * LEE as Doctor
            * Jules as Mayor
            """;
        using var client = new HttpClient(new Handler(_ => PartialCredits, source));
        var result = await new WikidataFilmography(client).CharactersAsync("tt1234567", Requested, default);
        Assert.Equal([
            new CreditProfile("Maya", Character: "Pilot", ImdbId: "nm1234567"),
            new CreditProfile("Noah", Character: "The Captain", ImdbId: "nm2345678"),
            new CreditProfile("Lee", ImdbId: "nm5678901"),
            new CreditProfile("Jules", Character: "Mayor")
        ], result.People);
        Assert.Equal(42L, result.WikipediaPageId);
    }

    [Fact]
    public async Task OnlyRequestedActorsCanTriggerOrReceiveArticleRoles()
    {
        const string payload = """
            {"results":{"bindings":[
              {"who":{"value":"nm1234567"},"name":{"value":"Maya"},"role":{"value":"Pilot"},"article":{"value":"https://en.wikipedia.org/wiki/The_Film"}},
              {"who":{"value":"nm2345678"},"name":{"value":"Unlisted"}}
            ]}}
            """;
        using var client = new HttpClient(new Handler(_ => payload));
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Maya" };
        var complete = await new WikidataFilmography(client).CharactersAsync("tt1234567", wanted, default);
        Assert.Equal("Pilot", Assert.Single(complete.People).Character);
        wanted.Add("Jules");
        using var fallback = new HttpClient(new Handler(_ => payload, "== Cast ==\n* Jules as Mayor\n* Other as Chef"));
        var filled = await new WikidataFilmography(fallback).CharactersAsync("tt1234567", wanted, default);
        Assert.Equal(["Pilot", "Mayor"], filled.People.Select(p => p.Character));
    }

    [Fact]
    public async Task OnlyRolesUsedFromTheArticleEarnAttribution()
    {
        using var client = new HttpClient(new Handler(_ => PartialCredits, "== Cast ==\n* Maya as Co-pilot\n* Sam as Cook"));
        var result = await new WikidataFilmography(client).CharactersAsync("tt1234567", Requested, default);
        Assert.Null(result.WikipediaPageId);
        Assert.Equal([
            new CreditProfile("Maya", Character: "Pilot", ImdbId: "nm1234567"),
            new CreditProfile("Noah", ImdbId: "nm2345678"),
            new CreditProfile("Lee", ImdbId: "nm5678901")
        ], result.People);
    }

    [Fact]
    public async Task ConflictingArticleLinksDoNotDiscardStructuredCreditsOrTriggerWikipedia()
    {
        const string payload = """
            {"results":{"bindings":[
              {"who":{"value":"nm2345678"},"name":{"value":"Noah"},"article":{"value":"https://en.wikipedia.org/wiki/The_Film"}},
              {"article":{"value":"https://en.wikipedia.org/wiki/Other"}}
            ]}}
            """;
        using var client = new HttpClient(new Handler(_ => payload));
        var result = await new WikidataFilmography(client).CharactersAsync("tt1234567", Requested, default);
        Assert.Null(result.WikipediaPageId);
        Assert.Equal(new CreditProfile("Noah", ImdbId: "nm2345678"), Assert.Single(result.People));
    }

    [Fact]
    public async Task InvalidIdentifiersAndCancellationNeverIssueRequests()
    {
        using var client = new HttpClient(new Handler(_ => throw new Xunit.Sdk.XunitException("Unexpected request")));
        var source = new WikidataFilmography(client);
        foreach (var id in new[] { "", "tt0001993", "nm123456", "nm12345678901", "nm123456７", "nm1234567\"", "nm1234567?q" })
            Assert.Null(await source.FindAsync(id, default));
        Assert.Null(await source.FindByTmdbIdAsync(0, default));
        Assert.Null(await source.FindTomatometerAsync("tt1234567\"", "movie", default));
        Assert.Null(await source.FindTomatometerAsync("tt1234567", "episode", default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.FindTomatometerAsync("tt1234567", "movie", new(true)));
        Assert.Empty((await source.CharactersAsync("nm1234567", Requested, default)).People);
        Assert.Empty((await source.CharactersAsync("tt1234567\"", Requested, default)).People);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.FindAsync("nm0001993", new(true)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.CharactersAsync("tt0816692", Requested, new(true)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{")]
    [InlineData("""{"results":{"bindings":{}}}""")]
    public async Task UnavailableOrMalformedRepliesRemainRetryable(string? payload)
    {
        using var client = new HttpClient(new Handler(_ => payload));
        Assert.Null(await new WikidataFilmography(client).FindAsync("nm0001993", default));
        Assert.Null(await new WikidataFilmography(client).FindTomatometerAsync("tt1234567", "movie", default));
        Assert.Empty((await new WikidataFilmography(client).CharactersAsync("tt0816692", Requested, default)).People);
    }

    private sealed class Handler(Func<string, string?> read, string? article = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.NotEmpty(request.Headers.UserAgent);
            Assert.Null(request.Headers.Authorization);
            if (request.RequestUri!.Host == "en.wikipedia.org")
            {
                Assert.NotNull(article);
                Assert.Equal("https://en.wikipedia.org/w/rest.php/v1/page/The_Film", request.RequestUri.AbsoluteUri);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { key = "The_Film", id = 42, source = article }))
                });
            }
            Assert.Equal("https://query.wikidata.org/sparql", request.RequestUri.GetLeftPart(UriPartial.Path));
            var payload = read(Uri.UnescapeDataString(request.RequestUri.Query));
            return Task.FromResult(new HttpResponseMessage(payload == null ? HttpStatusCode.BadGateway : HttpStatusCode.OK)
            {
                Content = new StringContent(payload ?? "")
            });
        }
    }
}
