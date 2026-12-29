using Nuvio.Domain.Metadata;

namespace Nuvio.Tests.Details;

public sealed class MetadataTests
{
    [Fact]
    public async Task DetailsFillMissingHeroFieldsWithoutErasingExistingArtwork()
    {
        using var fixture = new MetadataFixture();
        await fixture.ConnectAsync();
        fixture.Payload = """
            {"meta":{"name":"Show","logo":"file:///invalid.png","status":"Continuing","runtime":50,"imdbRating":8.1}}
            """;
        var preview = fixture.Title with { Logo = "https://art.test/logo.png", ReleaseInfo = "2022–" };
        var title = (await fixture.Service().LoadAsync(preview)).Data.Title;
        Assert.Equal(preview.Logo, title.Logo);
        Assert.Equal(preview.ReleaseInfo, title.ReleaseInfo);
        Assert.Equal("Continuing", title.Status);
        Assert.Equal("50m", title.Runtime);
        Assert.Equal(8.1f, title.ImdbRating);
        Assert.Null(preview.Status);
    }

    [Fact]
    public async Task AddonPortraitsJoinOrderedNamesAndSurviveProtectedSnapshot()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        var movie = f.Title with { ContentType = "movie" };
        f.Payload = """
            {"meta":{"name":"Film","cast":[" Ana ","Bo",{"name":"Cy","character":"Pilot"},null],
              "director":"Dee, Ana","app_extras":{
                "cast":[{"name":"ANA","photo":"https://art.example/a.jpg","character":" Mayor "},
                        {"name":"bo","photo":"https://user@art.example/private.jpg"},
                        {"name":" cy ","photo":"https://art.example/c.jpg"},{"photo":"https://art.example/missing.jpg"}],
                "directors":[{"name":"Dee","photo":"https://art.example/d.jpg"}]},
              "links":[{"category":"Cast","name":"Eli"},{"category":"Director","name":"ana"}]}}
            """;
        var first = await f.Service().LoadAsync(movie);
        Assert.Equal(["Ana", "Bo", "Cy", "Eli"], first.Data.Cast);
        Assert.Equal(["Dee", "Ana"], first.Data.Directors);
        Assert.Equal([
            new CreditProfile("Ana", "https://art.example/a.jpg", "Mayor"),
            new CreditProfile("Cy", "https://art.example/c.jpg", "Pilot"),
            new CreditProfile("Dee", "https://art.example/d.jpg")
        ], first.Data.CreditProfiles);
        f.Payload = null;
        var offline = await f.Service().LoadAsync(movie, refresh: true);
        Assert.True(offline.Offline);
        Assert.Equal(first.Data.CreditProfiles, offline.Data.CreditProfiles);
    }

    [Fact]
    public async Task AddonCreditNamesStayBoundedAndMalformedPicturesLeaveNamesAvailable()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        f.Payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            meta = new
            {
                name = "Film", director = new { name = "One", photo = "file:///local.png" },
                cast = Enumerable.Range(0, 100).Select(n => new { name = $"Actor {n}", photo = "http://art.example/plain.png" }),
                app_extras = new { cast = false, directors = new[] { " ", "https://art.example/invalid" } }
            }
        });
        var result = await f.Service().LoadAsync(f.Title with { ContentType = "movie" });
        Assert.Equal(Enumerable.Range(0, 24).Select(n => $"Actor {n}"), result.Data.Cast);
        Assert.Equal("One", Assert.Single(result.Data.Directors));
        Assert.Empty(result.Data.CreditProfiles);
    }

    [Fact]
    public async Task MovieCreditsMatchPhotosAndCharactersByNameAcrossProviders()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        f.Payload = """
            {"meta":{"name":"Film","cast":[{"name":"Ana","character":"Pilot"},{"name":"Bo","photo":"https://art.example/b.jpg"},
                {"name":"Removed","photo":"https://art.example/old.jpg"}]}}
            """;
        f.Tmdb = _ => """
            {"id":23,"credits":{"cast":[{"name":"BO","character":"Chief","profile_path":"//invalid"},
                {"name":"Ana","profile_path":"/a.jpg"},{"name":"Cy","profile_path":"/../invalid.jpg"}],
                "crew":[{"name":"Writer","job":"Writer","profile_path":"/w.jpg"},
                    {"name":"Dee","job":"Director","profile_path":"/d.jpg"}]}}
            """;
        var movie = f.Title with { ContentId = "tmdb:23", ContentType = "movie" };
        var result = await f.Service("en-US").LoadAsync(movie);
        Assert.Equal(["BO", "Ana", "Cy"], result.Data.Cast);
        Assert.Equal("Dee", Assert.Single(result.Data.Directors));
        Assert.Equal([
            new CreditProfile("BO", "https://art.example/b.jpg", "Chief"),
            new CreditProfile("Ana", "https://image.tmdb.org/t/p/w185/a.jpg", "Pilot"),
            new CreditProfile("Dee", "https://image.tmdb.org/t/p/w185/d.jpg")
        ], result.Data.CreditProfiles);
    }

    [Fact]
    public async Task DirectTrailerWinsOverWebLinkWithoutAcceptingOtherProtocolsOrCredentials()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        f.Payload = """
            {"meta":{"name":"Example","trailers":[{"source":"x1234567890"},{"source":"file:///private.mp4"},
            {"source":"https://abc@example.test/bad.mp4"},{"source":"https://example.test/page.html"}],
            "trailerStreams":[{"url":"https://example.test/trailer.mp4?key=private"}]}}
            """;
        var info = await f.Service().LoadAsync(f.Title);
        Assert.Equal("https://example.test/trailer.mp4?key=private", info.Data.Trailer?.Video);
        Assert.DoesNotContain("private", info.Data.ToString());
        f.Payload = """{"meta":{"name":"Example","trailerStreams":[{"ytId":"not/an/id"},{"ytId":"x1234567890"}]}}""";
        info = await f.Service().LoadAsync(f.Title, refresh: true);
        Assert.Equal("x1234567890", info.Data.Trailer?.YouTubeId);
        Assert.Null(info.Data.Trailer?.Video);
    }

    [Fact]
    public async Task ProtectedSnapshotRecoversOfflineWithoutSharingProfilesOrConfigurations()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync("private-config");
        var first = await f.Service().LoadAsync(f.Title);
        Assert.Equal("Provider", first.Data.Title.Name);
        Assert.Equal(f.Title.Poster, first.Data.Title.Poster);
        Assert.Equal(8.5f, first.Data.Title.ImdbRating);
        Assert.Equal(["One", "Two"], first.Data.Cast);
        Assert.Equal("Director", Assert.Single(first.Data.Directors));
        Assert.Empty(first.Data.CreditProfiles);
        Assert.Equal(7.2f, first.Data.Episodes[0].Rating);
        Assert.True(first.Data.Episodes[1].Upcoming(f.Now));
        Assert.False(first.SaveFailed);
        var file = Assert.Single(Directory.GetFiles(f.Root, "*.bin", SearchOption.AllDirectories));
        Assert.DoesNotContain("private-config", file);
        Assert.Equal(-1, File.ReadAllBytes(file).AsSpan().IndexOf("Provider synopsis"u8));
        f.Payload = null;
        Assert.False((await f.Service().LoadAsync(f.Title)).Offline);
        Assert.Equal(2, f.Requests.Count);
        f.Now = f.Now.AddDays(1);
        var old = await f.Service().LoadAsync(f.Title);
        Assert.True(old.Offline);
        Assert.Equal("Provider", old.Data.Title.Name);
        Assert.Empty((await f.Service(profile: "two").LoadAsync(f.Title)).Data.Episodes);
        await f.ConnectAsync("second-config");
        Assert.Empty((await f.Service().LoadAsync(f.Title)).Data.Episodes);
        await f.ConnectAsync("private-config");
        File.WriteAllText(file, "broken");
        Assert.Equal("Catalog", (await f.Service().LoadAsync(f.Title)).Data.Title.Name);
    }

    [Theory]
    [InlineData("""{"meta":{"id":"other","name":"Wrong"}}""")]
    [InlineData("""{"meta":{"type":"movie","name":"Wrong"}}""")]
    [InlineData("""{"meta":{"id":"tt1234567","videos":[]}}""")]
    [InlineData("""{"error":"invalid"}""")]
    public async Task MalformedOrUnrelatedRefreshRetainsEpisodes(string response)
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        await f.Service().LoadAsync(f.Title);
        f.Payload = response;
        var result = await f.Service().LoadAsync(f.Title, refresh: true);
        Assert.True(result.Offline);
        Assert.Equal("Provider", result.Data.Title.Name);
        Assert.Equal(2, result.Data.Episodes.Length);
    }

    [Fact]
    public async Task TmdbMergesSelectedLocaleByEpisodePositionWithoutChangingPlaybackIdentity()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        f.Tmdb = uri => uri.PathAndQuery switch
        {
            "/3/find/tt1234567?external_source=imdb_id" => """{"movie_results":[{"id":88}],"tv_results":[{"id":7}]}""",
            "/3/tv/7?language=fr-FR&append_to_response=credits,external_ids,videos" =>
                """
                {"id":7,"name":"Série","overview":"","vote_average":8.2,"poster_path":"/poster.jpg","backdrop_path":"//example.invalid",
                 "credits":{"cast":[{"name":"Acteur"}]},"created_by":[{"name":"Créateur","profile_path":"/creator.jpg"}]}
                """,
            "/3/tv/7/season/1?language=fr-FR" =>
                """{"season_number":1,"episodes":[{"episode_number":1,"name":"Pilote","air_date":"2000-01-01"},{"episode_number":2,"name":"Unknown"}]}""",
            _ => throw new InvalidOperationException()
        };
        var service = f.Service("fr-FR");
        var result = await service.LoadAsync(f.Title);
        Assert.True(result.Data.Localized);
        Assert.Equal("Série", result.Data.Title.Name);
        Assert.Equal("Provider synopsis", result.Data.Title.Description);
        Assert.Equal(f.Title.Background, result.Data.Title.Background);
        Assert.Equal("https://image.tmdb.org/t/p/w500/poster.jpg", result.Data.Title.Poster);
        Assert.Equal("Acteur", Assert.Single(result.Data.Cast));
        Assert.Equal("Créateur", Assert.Single(result.Data.Directors));
        Assert.Equal(new CreditProfile("Créateur", "https://image.tmdb.org/t/p/w185/creator.jpg"), Assert.Single(result.Data.CreditProfiles));
        Assert.Equal(8.2f, result.Data.TmdbRating);
        var localized = await service.SeasonAsync(result.Data, 1, false, default);
        Assert.Equal(2, localized.Episodes.Length);
        Assert.Equal("Pilote", localized.Episodes[0].Video.Title);
        Assert.Equal("V:A", localized.Episodes[0].Video.VideoId);
        Assert.Equal(result.Data.Episodes[0].Video.Released, localized.Episodes[0].Video.Released);
        Assert.Equal(result.Data.Episodes[0].Video.Thumbnail, localized.Episodes[0].Video.Thumbnail);
        Assert.Equal("Finale", localized.Episodes[1].Video.Title);
        Assert.Equal("Provider", (await f.Service().LoadAsync(f.Title)).Data.Title.Name);
        f.Tmdb = _ => null;
        Assert.Equal("Pilote", (await f.Service("fr-FR").SeasonAsync(result.Data, 1, true, default)).Episodes[0].Video.Title);
    }

    [Fact]
    public async Task ExplicitIdSkipsLookupAndOtherPrivateIdentifiersNeverReachTmdb()
    {
        using var f = new MetadataFixture();
        var service = f.Service("en-US");
        f.Tmdb = _ => """{"id":23,"title":"Translated","runtime":122}""";
        var movie = f.Title with { ContentId = "tmdb:23", ContentType = "movie" };
        var translated = await service.LoadAsync(movie);
        Assert.Equal("Translated", translated.Data.Title.Name);
        Assert.Equal("2h 2m", translated.Data.Title.Runtime);
        foreach (string id in new[] { "tt23/private", "opaque:77", "tmdb:12?key=private" })
            Assert.False((await service.LoadAsync(movie with { ContentId = id })).Data.Localized);
        Assert.Equal("/3/movie/23", Assert.Single(f.Requests).AbsolutePath);
    }

    [Fact]
    public async Task MismatchedExternalIdentityOrAmbiguousMatchesCannotChangeMetadata()
    {
        using var f = new MetadataFixture();
        await f.ConnectAsync();
        f.Tmdb = _ => """{"tv_results":[{"id":7},{"id":8}]}""";
        var fallback = await f.Service("es").LoadAsync(f.Title);
        Assert.True(fallback.TranslationFailed);
        Assert.Equal("Provider", fallback.Data.Title.Name);
        f.Tmdb = uri => uri.AbsolutePath.Contains("find")
            ? """{"tv_results":[{"id":7}]}""" : """{"id":7,"name":"Wrong","external_ids":{"imdb_id":"tt17"}}""";
        Assert.False((await f.Service("es").LoadAsync(f.Title, true)).Data.Localized);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Service().LoadAsync(f.Title, ct: cancel.Token));
    }
}
