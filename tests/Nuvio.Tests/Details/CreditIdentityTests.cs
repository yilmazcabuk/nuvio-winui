using Nuvio.Application.Details;
using Nuvio.Domain.Metadata;
using Nuvio.Infrastructure.Metadata;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Details;

public sealed class CreditIdentityTests
{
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
