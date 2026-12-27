using System.Net;
using System.Text.Json;
using Nuvio.Application.Tracking;
using Nuvio.Domain.Tracking;
using Nuvio.Infrastructure.Tracking;

namespace Nuvio.Tests.Tracking;

public sealed class TrackingRemoteTests
{
    private static TrackerState State(Tracker provider) => new(Guid.NewGuid(),
        new(provider, "client", "secret", "access", "refresh", long.MaxValue, "34", "Test"), false,
        TrackingSnapshot.Empty, [], [], []);

    [Theory]
    [InlineData(Tracker.Trakt, "api.trakt.tv", "/oauth/device/code", "/oauth/device/token", "/users/settings")]
    [InlineData(Tracker.Simkl, "api.simkl.com", "/oauth/pin", "/oauth/pin/ABCD", "/users/settings")]
    [InlineData(Tracker.MdbList, "api.mdblist.com", "/oauth/device-authorization/", "/oauth/token/", "/user")]
    public async Task DeviceConnectionUsesProviderOriginAndAuthorizesOnlyAfterApproval(
        Tracker provider, string host, string begin, string token, string user)
    {
        var calls = 0;
        using var client = new HttpClient(new Handler((request, body) =>
        {
            Assert.Equal(host, request.RequestUri!.Host);
            var path = request.RequestUri.AbsolutePath;
            if (path == user)
            {
                Assert.Equal("Bearer access", request.Headers.Authorization!.ToString());
                return Json("""{"user":{"username":"Test","ids":{"slug":"34"}},"account":{"id":34},"user_id":34}""");
            }
            Assert.Null(request.Headers.Authorization);
            if (provider == Tracker.Simkl) Assert.Contains("client_id=client", request.RequestUri.Query);
            else Assert.Contains("client", body);
            if (path == begin)
            {
                var uri = provider == Tracker.Simkl ? "https://simkl.com/pin" : "https://mdblist.com/device";
                return Json($$"""{"device_code":"device","user_code":"ABCD","result":"OK","verification_uri":"{{uri}}","expires_in":600}""");
            }
            Assert.Equal(token, path);
            if (calls++ == 0)
                return provider == Tracker.Simkl ? Json("""{"result":"KO"}""")
                    : Json("""{"error":"authorization_pending"}""", HttpStatusCode.BadRequest);
            return Json("""{"access_token":"access","refresh_token":"refresh","token_type":"bearer","expires_in":3600,"result":"OK"}""");
        }));
        var api = new TrackingRemote(client);
        var challenge = await api.BeginAsync(provider, "client", "secret", default);
        Assert.Equal("ABCD", challenge.UserCode);
        Assert.DoesNotContain("secret", challenge.ToString());
        Assert.Null(await api.PollAsync(challenge, default));
        var connected = await api.PollAsync(challenge, default);
        Assert.Equal("34", connected!.Subject);
        Assert.DoesNotContain("access", connected.ToString());
    }

    [Fact]
    public async Task RejectsUntrustedActivationLinksWithoutSendingCredentialsElsewhere()
    {
        foreach (var uri in new[] { "https://mdblist.com.evil.invalid", "http://mdblist.com", "https://x@mdblist.com" })
        {
            using var client = new HttpClient(new Handler((_, _) =>
                Json($$"""{"device_code":"secret","user_code":"ABCD","verification_uri":"{{uri}}","expires_in":600}""")));
            await Assert.ThrowsAsync<TrackingException>(() =>
                new TrackingRemote(client).BeginAsync(Tracker.MdbList, "id", "", default));
        }
    }

    [Fact]
    public async Task TraktPaginatesListsAndSendsEpisodeEventsWithoutPrivateFields()
    {
        using var client = new HttpClient(new Handler((request, body) =>
        {
            Assert.Equal("client", request.Headers.GetValues("trakt-api-key").Single());
            var url = request.RequestUri!;
            switch (url.AbsolutePath)
            {
                case "/users/me/watchlist/movies/rank":
                    var film = url.Query.Contains("page=1&") ? 1 : 2;
                    var reply = Json(JsonSerializer.Serialize(new[] { new { movie = new { title = "Film", ids = new { imdb = "tt110" + film } } } }));
                    reply.Headers.Add("X-Pagination-Page-Count", "2");
                    return reply;
                case "/sync/history/episodes":
                    return Json("""[{"show":{"title":"Series","ids":{"imdb":"tt987"}},"episode":{"season":2,"number":8}}]""");
                case "/scrobble/pause":
                    var message = JsonSerializer.Deserialize<JsonElement>(body);
                    Assert.Equal(8, message.GetProperty("episode").GetProperty("number").GetInt32());
                    Assert.Equal(52.5, message.GetProperty("progress").GetDouble());
                    Assert.DoesNotContain("private", body);
                    return Json("{}");
                default: return Json("[]");
            }
        }));
        var api = new TrackingRemote(client);
        var state = State(Tracker.Trakt);
        var snapshot = await api.ReadAsync(state, default);
        Assert.Equal(["tt1101", "tt1102"], snapshot.Lists.Single().Titles.Select(t => t.Id));
        var item = Assert.Single(snapshot.Watched);
        Assert.Equal(8, item.Episode);
        await api.SendAsync(state.Account, new(Guid.NewGuid(), TrackingAction.Pause,
            item with { Name = "private" }, "", 52.5, 0), default);
    }

    [Fact]
    public async Task SimklKeepsNewerRewatchMapsEpisodesAndSuppressesHiddenShows()
    {
        var calls = new List<string>();
        using var client = new HttpClient(new Handler((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            calls.Add(path);
            return path switch
            {
                "/sync/all-items/shows" => Json("""
                    {"shows":[{"status":"hold","show":{"title":"Hidden","ids":{"imdb":"tt123"}}},
                    {"status":"watching","show":{"title":"Visible","ids":{"imdb":"tt124"}},
                    "seasons":[{"number":1,"episodes":[{"number":5,"tvdb":{"season":2,"episode":3},"watched_at":"2026-01-01T00:00:00Z"}]}]}]}
                    """),
                "/sync/playback" => Json("""
                    [{"progress":40,"show":{"ids":{"imdb":"tt123"}},"episode":{"season":1,"number":1}},
                     {"progress":55,"paused_at":"2026-01-02T00:00:00Z","show":{"ids":{"imdb":"tt124"}},
                      "episode":{"season":1,"number":5,"tvdb_season":2,"tvdb_number":3}}]
                    """),
                "/sync/activities" => Json("""{"all":"v1"}"""),
                _ => Json("[]")
            };
        }));
        var api = new TrackingRemote(client);
        var state = State(Tracker.Simkl);
        var snapshot = await api.ReadAsync(state, default);
        var resume = Assert.Single(snapshot.Playback);
        Assert.True(Assert.Single(snapshot.Watched).Matches(resume.Title));
        Assert.Equal((2, 3), (resume.Title.Season!.Value, resume.Title.Episode!.Value));
        Assert.Equal("tt123", Assert.Single(snapshot.Hidden!).Id);
        Assert.Same(snapshot, await api.ReadAsync(state with { Snapshot = snapshot }, default));
        Assert.Equal(["/sync/activities", "/sync/all-items/shows", "/sync/all-items/movies", "/sync/all-items/anime",
            "/sync/playback", "/sync/activities"], calls);
    }

    [Fact]
    public async Task MdbListPreservesOptionalRowsSkipsHiddenListsAndRejectsRepeatedCursor()
    {
        var repeat = false;
        var limited = false;
        using var client = new HttpClient(new Handler((request, _) =>
        {
            var uri = request.RequestUri!;
            return uri.AbsolutePath switch
            {
                "/watchlist/items" => uri.Query.Contains("cursor=") && !repeat
                    ? Json("""{"shows":[{"title":"Show","ids":{"imdb":"tt101"}}],"movies":[{"id":543,"title":"Moon"}]}""")
                    : Json("""{"items":[{"mediatype":"movie","title":"Film","imdb_id":"tt102"}],"pagination":{"next_cursor":"x/1?"}}"""),
                "/lists/user" => Json("""[{"id":8,"type":"static","user_id":34,"name":"Hidden"}]"""),
                "/external/lists/user" => Json("{}", limited ? HttpStatusCode.TooManyRequests : HttpStatusCode.BadGateway),
                "/lists/liked" => Json("""{"lists":[]}"""),
                "/sync/watched" => Json("""
                    {"movies":[{"movie":{"ids":{"imdbid":"tt101"}}}],
                     "shows":[{"show":{"ids":{"tmdbid":101}},"seasons":[{"season":2,
                       "episodes":[{"number":4},{"number":5,"watched_at":"2025-01-01T12:34:56Z"}]}]}]}
                    """),
                "/sync/playback" => Json("[]"),
                _ => throw new InvalidOperationException("Unexpected hidden list or external fetch")
            };
        }));
        var api = new TrackingRemote(client);
        var state = State(Tracker.MdbList) with
        {
            Snapshot = new([new("external:4", "Prior", false, [])], [], []), HiddenLists = ["list:8"]
        };
        var result = await api.ReadAsync(state, default);
        Assert.Equal(["tt102", "tmdb:543", "tt101"], result.Lists[0].Titles.Select(t => t.Id));
        var watched = Assert.Single(result.Watched);
        Assert.Equal(("tmdb:101", 2, 5), (watched.Id, watched.Season!.Value, watched.Episode!.Value));
        Assert.Empty(result.Lists[1].Titles);
        Assert.Equal("Prior", result.Lists[2].Name);
        limited = true;
        Assert.Equal(TrackingFailure.RateLimited, (await Assert.ThrowsAsync<TrackingException>(() =>
            api.ReadAsync(state, default))).Reason);
        repeat = true;
        Assert.Equal(TrackingFailure.InvalidResponse, (await Assert.ThrowsAsync<TrackingException>(() =>
            api.ReadAsync(state, default))).Reason);
    }

    [Fact]
    public async Task MdbListChecksSingleTitleReceiptsForOwnedListsAndWatchlist()
    {
        var reply = """{"added":{"movies":1}}""";
        using var client = new HttpClient(new Handler((request, body) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            var row = JsonSerializer.Deserialize<JsonElement>(body).GetProperty("movies")[0];
            if (path == "/watchlist/items/add")
                Assert.Equal("tt123", row.GetProperty("ids").GetProperty("imdb").GetString());
            else
            {
                Assert.Equal("/lists/27/items/add", path);
                Assert.Equal("tt123", row.GetProperty("imdb").GetString());
            }
            return Json(reply);
        }));
        var remote = new TrackingRemote(client);
        var account = State(Tracker.MdbList).Account;
        var edit = new TrackingEdit(Guid.NewGuid(), TrackingAction.Add, new("tt123", "Private", false), "list:27", 0, 1);
        await remote.SendAsync(account, edit, default);
        reply = """{"added":0,"existing":1}""";
        await remote.SendAsync(account, edit with { ListId = "watchlist" }, default);
        foreach (var invalid in new[] { """{"added":2}""", """{"added":1,"not_found":1}""", """{"updated":1}""" })
        {
            reply = invalid;
            await Assert.ThrowsAsync<TrackingException>(() => remote.SendAsync(account, edit, default));
        }
    }

    [Fact]
    public async Task SimklListReceiptMustMatchTheRequestedStatus()
    {
        string to = "watching";
        using var client = new HttpClient(new Handler((request, body) =>
        {
            Assert.Equal("/sync/add-to-list", request.RequestUri!.AbsolutePath);
            Assert.Equal("watching", JsonSerializer.Deserialize<JsonElement>(body).GetProperty("shows")[0].GetProperty("to").GetString());
            return Json(JsonSerializer.Serialize(new { added = new { shows = new[] { new { to } } } }));
        }));
        var remote = new TrackingRemote(client);
        var account = State(Tracker.Simkl).Account;
        var edit = new TrackingEdit(Guid.NewGuid(), TrackingAction.Add, new("tt123", "Show", true), "watching", 0, 1);
        await remote.SendAsync(account, edit, default);
        to = "hold";
        await Assert.ThrowsAsync<TrackingException>(() => remote.SendAsync(account, edit, default));
    }

    [Fact]
    public async Task StalledBodyRespectsTheClientDeadlineAfterHeadersArrive()
    {
        using var client = new HttpClient(new Handler((_, _) => new(HttpStatusCode.OK) { Content = new StalledBody() }))
        {
            Timeout = TimeSpan.FromMilliseconds(80)
        };
        var remote = new TrackingRemote(client);
        var failure = await Assert.ThrowsAsync<TrackingException>(() =>
            remote.ReadAsync(State(Tracker.Simkl), default).WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(TrackingFailure.Unavailable, failure.Reason);
    }

    private sealed class StalledBody : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = -1; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new InvalidOperationException("Expected a body deadline.");
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct) =>
            Task.Delay(Timeout.Infinite, ct);
    }

    private static HttpResponseMessage Json(string value, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(value) };

    private sealed class Handler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https", request.RequestUri!.Scheme);
            return respond(request, request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct));
        }
    }
}
