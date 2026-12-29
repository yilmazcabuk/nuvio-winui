using Nuvio.Application.Details;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;

namespace Nuvio.Tests.Details;

public sealed class FilmographyTests
{
    private sealed class Credits : IPersonFilmography, ICreditPortraits
    {
        public List<string> Requests { get; } = [];
        public bool Supports(string manifest, string id) => manifest == "https://v3-cinemeta.strem.io/manifest.json";
        public Task<string?> FindAsync(string name, string? imdbId, CancellationToken ct) => throw new NotSupportedException();
        public Task<string?> PersonIdAsync(string name, CancellationToken ct)
        {
            Requests.Add(name);
            return Task.FromResult<string?>("nm1234567");
        }

        public Task<CharacterCredits> CharactersAsync(string id, IReadOnlySet<string> requested, CancellationToken ct)
        {
            Assert.True(requested.SetEquals(["One", "Three"]));
            Requests.Add(id);
            return Task.FromResult(new CharacterCredits([
                new("One", Character: "Mira", ImdbId: "nm0000001"),
                new("Two", Character: "Conflicting role"),
                new("Three", ImdbId: "nm0000003"),
                new("Director", Character: "Director's cameo"),
                new("Other", Character: "Unrelated")
            ]));
        }

        Task<FilmographyCredit[]?> IPersonFilmography.FindAsync(string id, CancellationToken ct)
        {
            Requests.Add(id);
            return Task.FromResult<FilmographyCredit[]?>([
                new(new("tt1234567", "series", "This title"), "Mira"),
                new(new("tt1234567", "movie", "This title with the wrong media type")),
                new(new("tt0000001", "movie", "Film") { ReleaseInfo = "2003" }),
                new(new("tt0000001", "movie", "Duplicate"), "First"),
                new(new("tt0000001", "movie", "Film"), " first "),
                new(new("tt0000001", "movie", "Film"), "Second"),
                new(new("tt0000001", "series", "Duplicate with the wrong media type")),
                new(new("tt0000002", "series", "Show") { ReleaseInfo = "2019" }, "Captain", 123)
            ]);
        }
        public Task<FilmographyCredit[]?> FindByTmdbIdAsync(int id, CancellationToken ct)
        {
            Requests.Add($"tmdb:{id}");
            return Task.FromResult<FilmographyCredit[]?>(null);
        }
    }

    [Fact]
    public async Task PublicCharacterEnrichmentRespectsRolesAndReusesTheActorsIdOnClick()
    {
        using var fixture = new MetadataFixture();
        var source = new Credits();
        await fixture.InstallAsync("https://v3-cinemeta.strem.io/manifest.json");
        var service = fixture.Service(portraits: source, filmography: source);
        var result = await service.LoadAsync(fixture.Title);
        Assert.Empty(source.Requests);
        var data = result.Data with
        {
            Cast = ["One", "Two", "Three", "Director"],
            CreditProfiles = [new("One", "https://image.test/one.jpg"), new("Two", Character: "Mayor")]
        };
        var filled = await service.WithCharactersAsync(result with { Data = data }, default);
        Assert.Equal([new CreditProfile("One", "https://image.test/one.jpg", "Mira", ImdbId: "nm0000001"),
            new CreditProfile("Two", Character: "Mayor"), new CreditProfile("Three", ImdbId: "nm0000003")],
            filled.Data.CreditProfiles);
        var related = await service.FilmographyAsync(filled, "One", default);
        Assert.Equal(["Show", "Film"], related!.Credits.Select(c => c.Title.Name));
        Assert.Equal(["Captain", "First / Second"], related.Credits.Select(c => c.Character));
        Assert.Equal(123L, related.Credits[0].WikipediaPageId);
        Assert.Null(related.Credits[1].WikipediaPageId);
        Assert.Equal(["tt1234567", "nm0000001"], source.Requests);
        await service.FilmographyAsync(filled, "Director", default);
        Assert.Equal(["Director", "nm1234567"], source.Requests.Skip(2));
        await service.FilmographyAsync(filled, "Three", default);
        Assert.Equal("nm0000003", source.Requests.Last());
    }

    [Fact]
    public async Task PrivateNamesAndUnknownPeopleAreNeverForwarded()
    {
        using var fixture = new MetadataFixture();
        await fixture.ConnectAsync();
        var source = new Credits();
        var service = fixture.Service(portraits: source, filmography: source);
        var origin = await service.LoadAsync(fixture.Title);
        Assert.Same(origin, await service.WithCharactersAsync(origin, default));
        Assert.Empty((await service.FilmographyAsync(origin, "One", default))!.Credits);
        Assert.Empty((await service.FilmographyAsync(origin with { PublicCredits = true }, "Other", default))!.Credits);
        Assert.Empty(source.Requests);
        var identified = origin with { Data = origin.Data with { CreditProfiles = [new("One", TmdbId: 42)] } };
        Assert.Null(await service.FilmographyAsync(identified, "One", default));
        Assert.Equal("tmdb:42", Assert.Single(source.Requests));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.FilmographyAsync(origin, "One", new(true)));
    }

    [Fact]
    public async Task TmdbKeepsDifferentMediaWithMatchingIdsAndResolvesOnlyTheSelectedItem()
    {
        using var fixture = new MetadataFixture();
        var service = fixture.Service("en");
        var origin = new DetailResult(new(fixture.Title, []) { TmdbId = 7, Cast = ["One"], CreditProfiles = [new("One", TmdbId: 82)] });
        fixture.Tmdb = uri => uri.AbsolutePath switch
        {
            "/3/person/82/combined_credits" =>
                """{"id":82,"cast":[{"media_type":"tv","id":7,"name":"Current"}],"crew":[{"media_type":"movie","id":7,"title":"Film"}]}""",
            "/3/movie/7/external_ids" => """{"id":7,"imdb_id":"tt0000022"}""",
            _ => throw new InvalidOperationException()
        };
        var result = await service.FilmographyAsync(origin, "One", default);
        Assert.True(result!.FromTmdb);
        var credit = Assert.Single(result.Credits);
        Assert.Null(credit.Character);
        var movie = credit.Title;
        Assert.Single(fixture.Requests);
        Assert.Equal("tt0000022", (await service.FilmographyTitleAsync(fixture.Title, movie, default)).ContentId);
        Assert.Equal("tmdb:7", movie.ContentId);
    }
}
