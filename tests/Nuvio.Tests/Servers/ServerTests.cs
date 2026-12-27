using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Nuvio.Application.Servers;
using Nuvio.Domain.Servers;
using Nuvio.Infrastructure.Servers;
using Nuvio.Infrastructure.Storage;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Servers;

public sealed class ServerTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nuvio-servers-");
    private const string Address = "https://media.example";
    private readonly TestClock clock = new();
    private readonly Fixture handler = new();
    private readonly HttpClient http;
    private readonly ServerProvider provider;

    public ServerTests()
    {
        http = new(handler);
        provider = new(http);
    }

    public void Dispose()
    {
        http.Dispose();
        directory.Delete(recursive: true);
    }

    private ProtectedProfileSnapshot<ServerState> Store(int slot = 1) =>
        new(Path.Combine(directory.FullName, slot.ToString()), "servers", DpapiProtector.Protect, DpapiProtector.Unprotect);
    private ServerService Service(int slot = 1) => new(Store(slot), provider, slot, clock);
    private static ServerLogin Login(ServerKind kind) =>
        new(kind, Address, "synthetic", kind == ServerKind.Plex ? "plex-token" : "pass-value", "Film", "0900");

    [Theory]
    [InlineData(ServerKind.Jellyfin, "/UserPlayedItems/ep-1?userId=user")]
    [InlineData(ServerKind.Emby, "/emby/Users/user/PlayedItems/ep-1")]
    public async Task PlayedEditsUseTheConnectedUser(ServerKind kind, string path)
    {
        var connection = await provider.ConnectAsync(Login(kind), clock.GetUtcNow(), default);
        var series = new ServerItem("show-1", "Show", ServerItemKind.Series);
        var episodes = await provider.BrowseAsync(connection, series, null, default);
        Assert.Equal(series.Id, episodes.Items[0].ParentId);
        Assert.False(episodes.Items[0].Played);
        Assert.True(episodes.Items[1].Played);
        await provider.SetPlayedAsync(connection, "ep-1", true, default);
        await provider.SetPlayedAsync(connection, "ep-1", false, default);
        Assert.Equal([$"POST {path}", $"DELETE {path}"], handler.Reports);
    }

    [Theory]
    [InlineData(ServerKind.Jellyfin, false)]
    [InlineData(ServerKind.Emby, true)]
    public async Task FailedPlayedWriteRollsBackEpisodeAndSeriesBeforeOneResync(ServerKind kind, bool failedResync)
    {
        var service = Service();
        var connection = await service.ConnectAsync(Login(kind));
        var series = new ServerItem("show-1", "Show", ServerItemKind.Series);
        var before = new ServerSeriesWatch(connection.Id, series, await service.BrowseAsync(connection.Id, series));
        handler.RejectPlayed = true;
        handler.FailRefreshPage = failedResync;
        List<ServerSeriesWatch> updates = [];
        var error = await Assert.ThrowsAsync<ServerException>(() =>
            service.SetEpisodePlayedAsync(before, "ep-1", true, updates.Add));

        Assert.Equal(ServerFailure.Rejected, error.Failure);
        Assert.Single(handler.Reports);
        Assert.Equal(2, handler.EpisodePages);
        Assert.Equal(failedResync ? 2 : 3, updates.Count);
        Assert.True(updates[0].Episodes.Items[0].Played);
        Assert.True(updates[0].Series.Played);
        Assert.True(updates[0].FullyWatched);
        Assert.All(updates.Skip(1), state =>
        {
            Assert.False(state.Episodes.Items[0].Played);
            Assert.True(state.Episodes.Items[1].Played);
            Assert.False(state.Series.Played);
            Assert.False(state.FullyWatched);
        });
        Assert.Same(before.Episodes, updates[1].Episodes);
        if (!failedResync) Assert.NotSame(before.Episodes, updates[2].Episodes);
    }

    [Fact]
    public async Task FailedUnmarkRestoresOnlyTheOriginalProfile()
    {
        var service = Service();
        var connection = await service.ConnectAsync(Login(ServerKind.Jellyfin));
        var series = new ServerItem("show-1", "Show", ServerItemKind.Series);
        var before = new ServerSeriesWatch(connection.Id, series, await service.BrowseAsync(connection.Id, series))
            .Edit("ep-1", true);
        List<ServerSeriesWatch> updates = [];
        await Assert.ThrowsAsync<ServerException>(() => Service(2).SetEpisodePlayedAsync(before, "ep-1", false, updates.Add));
        Assert.Empty(updates);
        Assert.Empty(handler.Reports);

        handler.RejectPlayed = true;
        handler.FailRefreshPage = true;
        await Assert.ThrowsAsync<ServerException>(() => service.SetEpisodePlayedAsync(before, "ep-1", false, updates.Add));
        Assert.False(updates[0].FullyWatched);
        Assert.Same(before, updates[1]);
        Assert.True(updates[1].FullyWatched);
        Assert.Equal(2, updates.Count);
        Assert.Single(handler.Reports);
    }

    [Fact]
    public async Task LastPageCannotCompleteTheSeriesWithoutEarlierEpisodes()
    {
        var service = Service();
        var connection = await service.ConnectAsync(Login(ServerKind.Jellyfin));
        var series = new ServerItem("show-1", "Show", ServerItemKind.Series);
        var before = new ServerSeriesWatch(connection.Id, series, await service.BrowseAsync(connection.Id, series, "80"), "80");
        List<ServerSeriesWatch> updates = [];
        await service.SetEpisodePlayedAsync(before, "ep-1", true, updates.Add);
        var after = Assert.Single(updates);
        Assert.False(after.FullyWatched);
        Assert.False(after.Series.Played);
        Assert.True(after.Episodes.Items[0].Played);
        Assert.False(before.Episodes.Items[0].Played);
        Assert.Single(handler.Reports);
        Assert.Equal(1, handler.EpisodePages);
    }

    [Theory]
    [InlineData(ServerKind.Jellyfin)]
    [InlineData(ServerKind.Emby)]
    [InlineData(ServerKind.Plex)]
    [InlineData(ServerKind.Silo)]
    public async Task ConnectBrowsePlayReportThenForgetOnlyInThisProfile(ServerKind kind)
    {
        var connection = await Service().ConnectAsync(Login(kind));
        var reloaded = Service();
        Assert.Equal(connection, Assert.Single(await reloaded.ListAsync()));
        Assert.Empty(await Service(2).ListAsync());
        var raw = File.ReadAllBytes(Path.Combine(directory.FullName, "1", "servers.bin"));
        Assert.Equal(-1, raw.AsSpan().IndexOf("token"u8));
        var stored = Assert.Single((await Store().LoadAsync(default))!.Connections);
        Assert.DoesNotContain("pass-value", JsonSerializer.Serialize(stored));
        Assert.DoesNotContain("0900", JsonSerializer.Serialize(stored));
        Assert.DoesNotContain("token", stored.ToString());
        var library = Assert.Single((await reloaded.BrowseAsync(connection.Id)).Items);
        Assert.Equal(ServerItemKind.Library, library.Kind);
        var movie = Assert.Single((await reloaded.BrowseAsync(connection.Id, library)).Items);
        Assert.True(movie.Playable);
        var playback = await reloaded.PlayAsync(connection.Id, movie);
        Assert.False(playback.Request.Session.IsCatalog);
        Assert.DoesNotContain("token", playback.Request.Session.ParentMetaId);
        playback.Update(1000, 100000, false, false);
        playback.Update(1200, 100000, false, false);
        playback.Update(2000, 100000, true, false);
        playback.Update(2100, 100000, false, false);
        playback.Seek();
        playback.Update(30000, 100000, false, false);
        clock.Now = clock.Now.AddSeconds(11);
        playback.Update(41000, 100000, false, false);
        playback.Update(100000, 100000, false, true);
        await playback.DisposeAsync();
        await playback.DisposeAsync();
        Assert.Equal(kind == ServerKind.Silo ? 5 : 6, handler.Reports.Count);
        if (kind == ServerKind.Plex)
        {
            Assert.Contains("state=paused", handler.Reports[1]);
            Assert.Contains("state=stopped", handler.Reports.Last());
            Assert.Contains("time=100000", handler.Reports.Last());
        }
        else if (kind == ServerKind.Silo)
        {
            Assert.Contains("\"is_paused\":true", handler.Reports[0]);
            Assert.Contains("DELETE /api/v2/playback/active", handler.Reports.Last());
            Assert.Contains("\"position\":100", handler.Reports.Last());
        }
        else
        {
            Assert.Contains("\"EventName\":\"Pause\"", handler.Reports[1]);
            Assert.Contains("/Sessions/Playing/Stopped", handler.Reports.Last());
            Assert.Contains("\"PositionTicks\":1000000000", handler.Reports.Last());
        }
        await reloaded.ForgetAsync(connection.Id);
        Assert.Empty(await Service().ListAsync());
        await Assert.ThrowsAsync<ServerException>(() => reloaded.BrowseAsync(connection.Id));
    }

    [Theory]
    [InlineData(ServerKind.Jellyfin)]
    [InlineData(ServerKind.Emby)]
    [InlineData(ServerKind.Plex)]
    [InlineData(ServerKind.Silo)]
    public async Task LoopbackStreamOnlyRelaysMediaRangesWithPinnedCredentials(ServerKind kind)
    {
        var server = await provider.ConnectAsync(Login(kind), clock.Now, default);
        await using var stream = await provider.OpenAsync(server, new("film", "Movie", ServerItemKind.Movie), default);
        var url = new Uri(stream.Source);
        Assert.True(url.IsLoopback);
        Assert.DoesNotContain("token", stream.Source);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(1, 3);
        request.Headers.Add("X-Untrusted", "other");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal("bytes 1-3/5", response.Content.Headers.ContentRange?.ToString());
        Assert.Equal("123", await response.Content.ReadAsStringAsync());
        Assert.False(response.Headers.Contains("X-Access"));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri(url, "/another/path")));
        Assert.Equal(1, handler.MediaRequests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SiloRefreshesOnceOnExpiryOrRejectionBeforeSavingRotatedCredentials(bool expired)
    {
        var server = await Service().ConnectAsync(Login(ServerKind.Silo));
        if (expired) clock.Now = clock.Now.AddHours(3);
        else handler.RejectOld = true;
        var service = Service();
        await Task.WhenAll(service.BrowseAsync(server.Id), service.BrowseAsync(server.Id));
        Assert.Equal(1, handler.Rotations);
        var saved = Assert.Single((await Store().LoadAsync(default))!.Connections);
        Assert.Equal("rotated-token", saved.Access);
        Assert.Equal("rotated-refresh", saved.Refresh);
        Assert.Equal("profile-token", saved.ProfileToken);
        await Service().BrowseAsync(server.Id);
        Assert.Equal(1, handler.Rotations);
    }

    [Fact]
    public async Task EarlyRefreshFallsBackOnlyWhileTokenRemainsValid()
    {
        var server = await Service().ConnectAsync(Login(ServerKind.Silo));
        handler.RenewalUnavailable = true;
        clock.Now = clock.Now.AddMinutes(31);
        Assert.Single((await Service().BrowseAsync(server.Id)).Items);
        Assert.Equal(1, handler.Rotations);
        clock.Now = clock.Now.AddMinutes(31);
        var unavailable = await Assert.ThrowsAsync<ServerException>(() => Service().BrowseAsync(server.Id));
        Assert.Equal(ServerFailure.Offline, unavailable.Failure);
        Assert.Equal("silo-token", Assert.Single((await Store().LoadAsync(default))!.Connections).Access);
        handler.RenewalUnavailable = false;
        Assert.Single((await Service().BrowseAsync(server.Id)).Items);
        Assert.Equal("rotated-token", Assert.Single((await Store().LoadAsync(default))!.Connections).Access);
    }

    [Fact]
    public async Task RequiredPinDoesNotTriggerTokenRenewal()
    {
        var server = await Service().ConnectAsync(Login(ServerKind.Silo));
        handler.PinExpired = true;
        var denied = await Assert.ThrowsAsync<ServerException>(() => Service().BrowseAsync(server.Id));
        Assert.Equal(ServerFailure.Profile, denied.Failure);
        Assert.Equal(0, handler.Rotations);
    }

    [Theory]
    [InlineData(ServerKind.Jellyfin)]
    [InlineData(ServerKind.Emby)]
    [InlineData(ServerKind.Plex)]
    public async Task RevocationRequiresSignInAndReplacesTheSameAccount(ServerKind kind)
    {
        var service = Service();
        var first = await service.ConnectAsync(Login(kind));
        handler.RevokeAccess = true;
        var denied = await Assert.ThrowsAsync<ServerException>(() => service.BrowseAsync(first.Id));
        Assert.Equal(ServerFailure.Expired, denied.Failure);
        Assert.Equal(0, handler.Rotations);
        var input = kind == ServerKind.Plex ? new ServerLogin(kind, Address, "", "replacement") : Login(kind);
        var next = await service.ConnectAsync(input);
        Assert.Equal(first.Id, next.Id);
        Assert.Single((await Service().BrowseAsync(next.Id)).Items);
        Assert.Equal("replacement", Assert.Single((await Store().LoadAsync(default))!.Connections).Access);
    }

    [Fact]
    public async Task RejectedReauthenticationPreservesOldConnectionAndIdentity()
    {
        var server = await Service().ConnectAsync(Login(ServerKind.Jellyfin));
        handler.RejectLogin = true;
        await Assert.ThrowsAsync<ServerException>(() => Service().ConnectAsync(Login(ServerKind.Jellyfin)));
        Assert.Equal(server, Assert.Single(await Service().ListAsync()));
        handler.RejectLogin = false;
        Assert.Equal(server.Id, (await Service().ConnectAsync(Login(ServerKind.Jellyfin))).Id);
        Assert.Single(await Service().ListAsync());
    }

    [Fact]
    public async Task SiloRejectsBadPinOrOffsitePlanAndClosesUnexpectedSession()
    {
        var unverified = new ServerLogin(ServerKind.Silo, Address, "synthetic", "pass-value", "Film", "");
        await Assert.ThrowsAsync<ServerException>(() => Service().ConnectAsync(unverified));
        Assert.Empty(await Service().ListAsync());
        var server = await Service().ConnectAsync(Login(ServerKind.Silo));
        handler.Offsite = true;
        await Assert.ThrowsAsync<ServerException>(() => Service().PlayAsync(server.Id, new("film", "Movie", ServerItemKind.Movie)));
        Assert.Contains("DELETE /api/v2/playback/active", Assert.Single(handler.Reports));
    }

    [Theory]
    [InlineData("http://media.example")]
    [InlineData("https://user@media.example")]
    [InlineData("https://media.example?key=private")]
    [InlineData("https://media.example/#key")]
    [InlineData("file:///c:/fixture")]
    public async Task InvalidAddressesNeverReceiveCredentials(string address)
    {
        var login = new ServerLogin(ServerKind.Jellyfin, address, "synthetic", "pass-value");
        var error = await Assert.ThrowsAsync<ServerException>(() => Service().ConnectAsync(login));
        Assert.Equal(ServerFailure.InvalidAddress, error.Failure);
        Assert.Equal(0, handler.Calls);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Fixture : HttpMessageHandler
    {
        public bool RejectOld, RejectLogin, Offsite, RenewalUnavailable, PinExpired, RevokeAccess;
        public bool RejectPlayed, FailRefreshPage;
        public int Calls, Rotations, MediaRequests, EpisodePages;
        public List<string> Reports { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var uri = request.RequestUri!;
            Assert.Equal("media.example", uri.Host);
            Assert.DoesNotContain("token", uri.Query);
            Assert.DoesNotContain("pass-value", uri.Query);
            var emby = uri.AbsolutePath.StartsWith("/emby/");
            var path = emby ? uri.AbsolutePath[5..] : uri.AbsolutePath;
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (path.StartsWith("/api/"))
            {
                Assert.True(request.Headers.Contains("X-Silo-Device-Id"));
                if (path is "/api/v2/auth/login" or "/api/v2/system/info" or "/api/v2/auth/refresh")
                    Assert.Null(request.Headers.Authorization);
                else if (path.StartsWith("/api/v2/profiles")) Assert.Equal("silo-token", request.Headers.Authorization?.Parameter);
                else
                {
                    Assert.Equal("film", request.Headers.GetValues("X-Profile-Id").Single());
                    Assert.Equal("profile-token", request.Headers.GetValues("X-Profile-Token").Single());
                    if (PinExpired)
                        return new(HttpStatusCode.Unauthorized)
                        {
                            Content = new StringContent("""{"type":"/errors/profile_verification_required"}""")
                        };
                    if (RejectOld && request.Headers.Authorization?.Parameter == "silo-token")
                        return new(HttpStatusCode.Unauthorized);
                    Assert.Equal(Rotations == 0 || RenewalUnavailable ? "silo-token" : "rotated-token", request.Headers.Authorization?.Parameter);
                }
            }
            else if (path is "/" or "/:/timeline" || path.StartsWith("/library/"))
            {
                var token = request.Headers.GetValues("X-Plex-Token").Single();
                if (RevokeAccess && token == "plex-token") return new(HttpStatusCode.Unauthorized);
                Assert.Equal(RevokeAccess ? "replacement" : "plex-token", token);
            }
            else
            {
                var auth = request.Headers.GetValues(emby ? "X-Emby-Authorization" : "Authorization").Single();
                if (path is not ("/System/Info/Public" or "/Users/AuthenticateByName"))
                {
                    if (RevokeAccess && auth.Contains("media-token")) return new(HttpStatusCode.Unauthorized);
                    Assert.Contains(RevokeAccess ? "Token=\"replacement\"" : "Token=\"media-token\"", auth);
                }
            }

            if (path == "/Users/AuthenticateByName")
            {
                if (RejectLogin) return new(HttpStatusCode.Unauthorized);
                Assert.Contains("\"Pw\":\"pass-value\"", body);
            }
            if (path == "/api/v2/auth/refresh")
            {
                Assert.Contains("\"refresh_token\":\"refresh-token\"", body);
                Rotations++;
                if (RenewalUnavailable) return new(HttpStatusCode.ServiceUnavailable);
            }
            if (path is "/UserPlayedItems/ep-1" or "/Users/user/PlayedItems/ep-1")
            {
                Reports.Add($"{request.Method} {uri.PathAndQuery}");
                return new(RejectPlayed ? HttpStatusCode.Forbidden : HttpStatusCode.NoContent);
            }
            if (path == "/Shows/show-1/Episodes")
            {
                EpisodePages++;
                if (FailRefreshPage) return new(HttpStatusCode.ServiceUnavailable);
            }
            if (path == "/api/v2/playback/start") Assert.Contains("\"protocol_version\":3", body);
            if (path.StartsWith("/Sessions/Playing") || path == "/:/timeline" || path.StartsWith("/api/v2/playback/active"))
            {
                Reports.Add($"{request.Method} {uri.PathAndQuery} {body}");
                return new(HttpStatusCode.NoContent);
            }
            if (path is "/Videos/film/stream" or "/library/parts/1/clip.mp4" or "/api/v2/stream")
            {
                MediaRequests++;
                Assert.Equal("bytes=1-3", request.Headers.Range?.ToString());
                Assert.False(request.Headers.Contains("X-Untrusted"));
                var stream = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new StringContent("123") };
                stream.Content.Headers.ContentRange = new(1, 3, 5);
                stream.Headers.Add("X-Access", "synthetic");
                return stream;
            }
            string payload = path switch
            {
                "/System/Info/Public" => "{\"Id\":\"server\"}",
                "/Shows/show-1/Episodes" => """
                    {"Items":[
                      {"Name":"One","Id":"ep-1","Type":"Episode","ParentIndexNumber":1,"IndexNumber":1,"UserData":{"Played":false}},
                      {"Name":"Two","Id":"ep-2","Type":"Episode","ParentIndexNumber":1,"IndexNumber":2,"UserData":{"Played":true}}
                    ]}
                    """,
                "/Users/AuthenticateByName" => """{"User":{"Id":"user"},"AccessToken":"media-token"}"""
                    .Replace("media-token", RevokeAccess ? "replacement" : "media-token"),
                "/Users/user/Views" => """{"Items":[{"Name":"Library","Id":"catalog","CollectionType":"movies"}]}""",
                "/Users/user/Items" => """{"Items":[{"Name":"Movie","Id":"film","Type":"Movie"}]}""",
                "/Items/film/PlaybackInfo" => """{"PlaySessionId":"session","MediaSources":[{"Id":"original"}]}""",
                "/" => """{"MediaContainer":{"machineIdentifier":"machine"}}""",
                "/library/sections" => """{"MediaContainer":{"Directory":[{"key":"catalog","title":"Library","type":"movie"}]}}""",
                "/library/sections/catalog/all" => """{"MediaContainer":{"Metadata":[{"title":"Movie","type":"movie","ratingKey":"film"}]}}""",
                "/library/metadata/film" => """{"MediaContainer":{"Metadata":[{"ratingKey":"film","Media":[{"Part":[{"key":"/library/parts/1/clip.mp4"}]}]}]}}""",
                "/api/v2/system/info" => """{"api_major":2}""",
                "/api/v2/auth/login" => """{"access_token":"silo-token","refresh_token":"refresh-token","expires_in":3600,"user":{"id":"user"}}""",
                "/api/v2/auth/refresh" => """{"access_token":"rotated-token","refresh_token":"rotated-refresh","expires_in":3600}""",
                "/api/v2/profiles" => """{"items":[{"name":"Film","id":"film","has_pin":true}]}""",
                "/api/v2/profiles/film/verify-pin" => """{"valid":true,"profile_token":"profile-token"}""",
                "/api/v2/user/libraries" => """{"items":[{"name":"Library","id":"catalog","type":"movie"}]}""",
                "/api/v2/catalog" => """{"items":[{"title":"Movie","content_id":"film","type":"movie"}]}""",
                "/api/v2/playback/capabilities" => """{"allowed":true,"state":"available","installation_id":"installation","protocol_versions":[3],"features":["sequenced_progress_v1"]}""",
                "/api/v2/watch/film" => """{"versions":[{"file_id":"file"}]}""",
                "/api/v2/playback/start" => """{"outcome":"playable","session_id":"active","playback_plan":{"delivery":"original_http","stream":{"url":"/api/v2/stream"}}}"""
                    .Replace("/api/v2/stream", Offsite ? "https://offsite.example/stolen" : "/api/v2/stream"),
                _ => throw new InvalidOperationException(path)
            };
            return new(HttpStatusCode.OK) { Content = new StringContent(payload) };
        }
    }
}
