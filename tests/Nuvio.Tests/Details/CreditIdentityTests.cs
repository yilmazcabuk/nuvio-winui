using Nuvio.Application.Details;
using Nuvio.Domain.Metadata;
using Nuvio.Infrastructure.Metadata;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Details;

public sealed class CreditIdentityTests
{
    [Fact]
    public async Task EncodedCastAndLinkedPeopleShareOneIdentityBeforeMatchingCredits()
    {
        using var fixture = new MetadataFixture();
        await fixture.ConnectAsync();
        fixture.Payload = """
            {"meta":{"name":"Example",
              "cast":["Vincent D&apos;Onofrio","Vincent D'Onofrio","https&#58;//private.example/person"],
              "director":"Jo O&#39;Neil, Jo O'Neil",
              "app_extras":{"cast":[{"name":"Vincent D&#39;Onofrio","character":"Wilson &quot;Kingpin&quot; Fisk",
                "photo":"https://art.example/v.jpg?a=1&amp;b=2","imdbId":"nm1234567"}]},
              "links":[{"category":"Cast","name":"Vincent D&amp;apos;Onofrio","tmdbId":42}]}}
            """;

        var result = await fixture.Service().LoadAsync(fixture.Title with { ContentType = "movie" });
        Assert.Equal("Vincent D'Onofrio", Assert.Single(result.Data.Cast));
        Assert.Equal("Jo O'Neil", Assert.Single(result.Data.Directors));
        Assert.Equal(new CreditProfile("Vincent D'Onofrio", "https://art.example/v.jpg?a=1&amp;b=2",
            "Wilson \"Kingpin\" Fisk", 42, "nm1234567"), Assert.Single(result.Data.CreditProfiles));
    }

    [Fact]
    public async Task ExistingEncodedCreditsAreReadableFromCacheWithoutAProviderRequest()
    {
        const string manifest = "https://fixture.example/test/manifest.json";
        using var fixture = new MetadataFixture();
        await fixture.InstallAsync(manifest);
        var film = fixture.Title with { ContentType = "movie" };
        var store = new ProtectedMetadataStore(Path.Combine(fixture.Root, "one"),
            DpapiProtector.Protect, DpapiProtector.Unprotect);
        var data = new TitleDetails(film, [])
        {
            Cast = ["Vincent D&apos;Onofrio", "Vincent D'Onofrio"],
            Directors = ["Jo O&#39;Neil"],
            CreditProfiles = [new("Vincent D&apos;Onofrio", "https://art.example/v.jpg", "King &amp; Mayor", 42, "nm1234567")]
        };
        await store.WriteAsync(new([manifest], "movie", film.ContentId, ""), "title",
            new DetailResult(data, fixture.Now) { CreditIdsParsed = true }, default);
        fixture.Requests.Clear();

        var saved = await fixture.Service().LoadAsync(film);
        Assert.Empty(fixture.Requests);
        Assert.Equal("Vincent D'Onofrio", Assert.Single(saved.Data.Cast));
        Assert.Equal("Jo O'Neil", Assert.Single(saved.Data.Directors));
        Assert.Equal(new CreditProfile("Vincent D'Onofrio", "https://art.example/v.jpg", "King & Mayor", 42, "nm1234567"),
            Assert.Single(saved.Data.CreditProfiles));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("fr", true)]
    public async Task LegacyCreditsSurviveOfflineAndRefreshOnceForPersonIds(string language, bool localized)
    {
        const string manifest = "https://fixture.example/private/manifest.json";
        const string profile = "legacy";
        using var fixture = new MetadataFixture();
        await fixture.InstallAsync(manifest);
        var film = fixture.Title with { ContentType = "movie", ContentId = "tmdb:14" };
        var store = new ProtectedMetadataStore(Path.Combine(fixture.Root, profile),
            DpapiProtector.Protect, DpapiProtector.Unprotect);
        var key = new MetadataKey([manifest], "movie", film.ContentId, language);
        await store.WriteAsync(key, "title", new
        {
            Data = new TitleDetails(film, []) { Cast = ["Alex"], Localized = localized },
            FetchedAt = fixture.Now, PublicCredits = false
        }, default);

        fixture.Payload = null;
        var offline = await fixture.Service(language, profile).LoadAsync(film);
        Assert.True(offline.Offline);
        Assert.Equal("Alex", Assert.Single(offline.Data.Cast));

        fixture.Payload = """{"meta":{"name":"Film","cast":[{"name":"Alex","tmdbId":25}]}}""";
        fixture.Tmdb = _ => """{"id":14,"credits":{"cast":[{"name":"Alex","id":42}]}}""";
        var fresh = await fixture.Service(language, profile).LoadAsync(film);
        Assert.Equal(localized ? 42 : 25, Assert.Single(fresh.Data.CreditProfiles).TmdbId);
        fixture.Requests.Clear();
        var saved = await fixture.Service(language, profile).LoadAsync(film);
        Assert.Equal(fresh.Data.CreditProfiles, saved.Data.CreditProfiles);
        Assert.Empty(fixture.Requests);
    }

    [Fact]
    public void ConflictingPersonIdsPreventMixingNamesakesAcrossSources()
    {
        var original = new TitleDetails(new("tt1234567", "movie", "Film"), [])
        {
            Cast = ["Alex", "Jo", "Morgan"],
            CreditProfiles = [
                new("Alex", "https://art.example/old.jpg", "Chief", 12, "nm0000001"),
                new("Jo", "https://art.example/other.jpg", "Pilot", 13, "nm0000002"),
                new("Morgan", "https://art.example/morgan.jpg", "Mayor", 14, "nm0000003")
            ]
        };
        var translated = new TitleDetails(original.Title, [])
        {
            CreditProfiles = [
                new("ALEX", TmdbId: 21),
                new("Jo", ImdbId: "nm0000004"),
                new("Morgan", Character: "Leader", TmdbId: 14)
            ]
        };
        Assert.Equal([
            new CreditProfile("Alex", TmdbId: 21),
            new CreditProfile("Jo", ImdbId: "nm0000004"),
            new CreditProfile("Morgan", "https://art.example/morgan.jpg", "Leader", 14, "nm0000003")
        ], original.Overlay(translated).CreditProfiles);
    }
}
