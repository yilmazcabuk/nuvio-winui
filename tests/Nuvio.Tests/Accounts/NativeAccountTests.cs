using System.Net;
using System.Text.Json;
using Nuvio.Application.Accounts;
using Nuvio.Infrastructure.Accounts;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests : IDisposable
{
    private const string Server = "https://fixture.invalid/base";
    private const string Discovery = """
        {"service":"nuvio","version":2,"api_version":"v1","self_hosted":true,
         "backend_url":"https://fixture.invalid/base/",
         "capabilities":{"email_password_auth":true,"tv_login":true,"signup_enabled":true}}
        """;
    private const string Tokens = """
        {"access_token":"access","refresh_token":"refresh","expires_in":900,"token_type":"Bearer",
         "user":{"id":"account-1","email":"guest@example.invalid"}}
        """;
    private const string Profiles = """
        [{"id":"profile-1","name":"Alex","profile_index":1,"pin_enabled":false,"avatar_color_hex":"#110055"},
         {"id":"profile-2","name":"River","profile_index":2,"pin_enabled":true,"avatar_url":null}]
        """;
    private const string Library = """
        {"cursor":24,"items":[{"content_id":"film-1","content_type":"movie","name":"Eclipse",
         "poster":"poster","background":"backdrop","description":"A journey","release_info":"2026",
         "imdb_rating":8.1,"genres":["Nature"],"addon_base_url":"addon","added_at":24,"status":"watching"}]}
        """;

    private sealed record Call(string Method, string Address, string? Auth, string? Body, string? ApiKey = null,
        string? ProfileId = null, string? IfMatch = null)
    {
        public JsonElement Data => JsonSerializer.Deserialize<JsonElement>(Body!);
    }

    private sealed class Handler : HttpMessageHandler
    {
        public List<Call> Calls { get; } = [];
        public Queue<HttpResponseMessage> Replies { get; } = new();
        public Action<Call>? BeforeResponse { get; set; }

        public void Reply(string data, HttpStatusCode status = HttpStatusCode.OK) =>
            Replies.Enqueue(new HttpResponseMessage(status) { Content = new StringContent(data) });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add(new Call(request.Method.Method, request.RequestUri!.AbsoluteUri,
                request.Headers.Authorization?.ToString(),
                request.Content == null ? null : await request.Content.ReadAsStringAsync(ct),
                request.Headers.TryGetValues("apikey", out var keys) ? keys.Single() : null,
                request.Headers.TryGetValues("X-Nuvio-Profile-Id", out var ids) ? ids.Single() : null,
                request.Headers.IfMatch.SingleOrDefault()?.ToString()));
            BeforeResponse?.Invoke(Calls[^1]);
            return Replies.Dequeue();
        }
    }

    private readonly Handler handler = new();
    private readonly HttpClient client;
    private readonly AccountService accounts;

    public NativeAccountTests()
    {
        client = new HttpClient(handler);
        accounts = new AccountService(new NativeAccountGateway(client));
    }

    public void Dispose() => client.Dispose();

    private Task<IAccountSession> SignIn(bool signUp = false)
    {
        handler.Reply(Discovery);
        handler.Reply(Tokens, signUp ? HttpStatusCode.Created : HttpStatusCode.OK);
        return accounts.LoginAsync("fixture.invalid/base/.well-known/nuvio", " guest@example.invalid ", " password ", signUp);
    }

    [Theory]
    [InlineData(false, "login")]
    [InlineData(true, "signup")]
    public async Task SignsInOnlyAfterNativeDiscovery(bool signUp, string operation)
    {
        var session = await SignIn(signUp);
        Assert.Equal("guest@example.invalid", session.Email);
        Assert.Equal(Server, session.Server);
        Assert.Equal("account-1", session.UserId);
        Assert.Equal(new Call("GET", Server + "/.well-known/nuvio", null, null), handler.Calls[0]);
        var sent = handler.Calls[1];
        Assert.Equal(Server + "/v1/auth/" + operation, sent.Address);
        Assert.Equal("POST", sent.Method);
        Assert.Null(sent.Auth);
        Assert.Equal("guest@example.invalid", sent.Data.GetProperty("email").GetString());
        Assert.Equal(" password ", sent.Data.GetProperty("password").GetString());
        Assert.Equal("Windows", sent.Data.GetProperty("device").GetProperty("platform").GetString());
    }

    [Theory]
    [InlineData("https://name:secret@fixture.invalid")]
    [InlineData("http://fixture.invalid")]
    [InlineData("https://fixture.invalid/?q=1")]
    [InlineData("https://fixture.invalid/#profile")]
    [InlineData("file:///test")]
    [InlineData(" ")]
    public async Task RejectsUnsafeAddressesBeforeDiscovery(string server)
    {
        await Assert.ThrowsAsync<AccountException>(() => accounts.LoginAsync(server, "mail", "password", false));
        Assert.Empty(handler.Calls);
    }

    [Theory]
    [InlineData("https://fixture.invalid/base/", "https://other.invalid/base")]
    [InlineData("https://fixture.invalid/base/", "https://fixture.invalid/elsewhere")]
    [InlineData("https://fixture.invalid/base/", "http://localhost")]
    [InlineData("\"version\":2", "\"version\":1")]
    [InlineData("\"api_version\":\"v1\"", "\"api_version\":\"v2\"")]
    [InlineData("\"self_hosted\":true", "\"self_hosted\":false")]
    [InlineData("\"signup_enabled\":true", "\"signup_enabled\":false")]
    [InlineData("\"email_password_auth\":true", "\"email_password_auth\":false")]
    public async Task UnconfirmedDestinationsNeverReceiveCredentials(string from, string to)
    {
        handler.Reply(Discovery.Replace(from, to));
        await Assert.ThrowsAsync<AccountException>(() => accounts.LoginAsync(Server, "mail", "password", true));
        Assert.Null(Assert.Single(handler.Calls).Body);
    }

    [Fact]
    public async Task PasswordSignInAllowsLocalDevelopment()
    {
        const string local = "http://127.0.0.1:8080";
        handler.Reply(Discovery.Replace(Server, local));
        handler.Reply(Tokens);
        Assert.Equal(local, (await accounts.LoginAsync(local + "/", "mail", "password", false)).Server);
    }

    [Fact]
    public async Task LockedProfileNeedsFreshPinSuccessBeforeLoadingItsMetadata()
    {
        var session = await SignIn();
        handler.Reply(Profiles);
        var profiles = await accounts.ProfilesAsync(session);
        Assert.Equal("#110055", profiles[0].AvatarColorHex);
        var profile = profiles[1];
        Assert.Equal("River", profile.Name);
        await Assert.ThrowsAsync<AccountException>(() => accounts.LibraryAsync(session, profile, "123x"));
        await Assert.ThrowsAsync<AccountException>(() => accounts.LibraryAsync(session, profile with { PinEnabled = false }, null));
        Assert.Equal(3, handler.Calls.Count);
        handler.Reply("""{"unlocked":false,"retry_after_seconds":12}""");
        var denied = await Assert.ThrowsAsync<AccountException>(() => accounts.LibraryAsync(session, profile, "0123"));
        Assert.Contains("12 seconds", denied.Message);
        handler.Reply("""{"unlocked":true,"retry_after_seconds":0}""");
        handler.Reply(Profiles);
        handler.Reply(Library);
        handler.Reply(Profiles);
        var film = Assert.Single(await accounts.LibraryAsync(session, profile, "4321"));
        Assert.Equal("Eclipse", film.Name);
        Assert.Null(film.Runtime);
        Assert.Equal("Nature", Assert.Single(film.Genres));
        Assert.Equal(8.1f, film.ImdbRating);
        Assert.Equal("backdrop", film.Background);
        Assert.Equal("watching", film.Status);
        Assert.Equal(24, film.AddedAt);
        Assert.Equal(Server + "/v1/profiles", handler.Calls[2].Address);
        Assert.Equal(Server + "/v1/profiles/2/pin/verify", handler.Calls[3].Address);
        Assert.Equal("0123", handler.Calls[3].Data.GetProperty("pin").GetString());
        Assert.Equal(Server + "/v1/sync/profiles/2/library", handler.Calls[6].Address);
        Assert.All(handler.Calls.Skip(2), call => Assert.Equal("Bearer access", call.Auth));
    }

    [Fact]
    public async Task RefreshesOnceThenRevokesTheRotatedSession()
    {
        var session = await SignIn();
        handler.Reply("", HttpStatusCode.Unauthorized);
        handler.Reply(Tokens.Replace("access\"", "access-2\"").Replace("refresh\"", "refresh-2\""));
        handler.Reply(Profiles);
        var profile = (await accounts.ProfilesAsync(session))[0];
        handler.Reply(Profiles);
        handler.Reply(Library);
        handler.Reply(Profiles);
        Assert.Single(await accounts.LibraryAsync(session, profile, null));
        handler.Reply("", HttpStatusCode.NoContent);
        await accounts.LogoutAsync(session);
        Assert.Equal(Server + "/v1/auth/refresh", handler.Calls[3].Address);
        Assert.Null(handler.Calls[3].Auth);
        Assert.Equal("refresh", handler.Calls[3].Data.GetProperty("refresh_token").GetString());
        Assert.Equal("Bearer access-2", handler.Calls[4].Auth);
        Assert.Equal("Bearer access-2", handler.Calls[5].Auth);
        Assert.Equal(Server + "/v1/auth/logout", handler.Calls[^1].Address);
        Assert.Equal("refresh-2", handler.Calls[^1].Data.GetProperty("refresh_token").GetString());
        await Assert.ThrowsAsync<AccountException>(() => accounts.ProfilesAsync(session));
        await Assert.ThrowsAsync<AccountException>(() => accounts.LibraryAsync(session, profile, null));
    }

    [Theory]
    [InlineData("93 min", "1h 33m")]
    [InlineData("1 hour 33 minutes", "1h 33m")]
    [InlineData(" 1:03 ", "1h 3m")]
    [InlineData("120", "2h")]
    [InlineData(" 44M ", "44m")]
    [InlineData("unknown", "unknown")]
    [InlineData("0", null)]
    [InlineData(" ", null)]
    public async Task OptionalRuntimeMatchesTheCatalogFormat(string runtime, string? expected)
    {
        var session = await SignIn();
        handler.Reply(Profiles);
        var profile = (await accounts.ProfilesAsync(session))[0];
        handler.Reply(Profiles);
        handler.Reply(Library.Replace("\"added_at\":24", $"\"added_at\":24,\"runtime\":\"{runtime}\""));
        handler.Reply(Profiles);
        Assert.Equal(expected, Assert.Single(await accounts.LibraryAsync(session, profile, null)).Runtime);
    }

    [Fact]
    public async Task DoesNotReflectServerErrorsToTheUi()
    {
        handler.Reply(Discovery);
        handler.Reply("""{"error":"unauthorized","message":"password or token"}""", HttpStatusCode.Unauthorized);
        var error = await Assert.ThrowsAsync<AccountException>(() => accounts.LoginAsync(Server, "mail", "password", false));
        Assert.DoesNotContain("token", error.Message);
    }

    private sealed class Reporter(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    private const string Challenge = """
        {"code":"ABCD-1234","device_nonce":"a+/b","expires_at":"2099-01-01T00:00:00Z","poll_interval_seconds":1}
        """;

    [Fact]
    public async Task ExchangesOnlyApprovedCodesWithTheOriginalNonce()
    {
        handler.Reply(Discovery);
        handler.Reply(Challenge, HttpStatusCode.Created);
        const string pending = """{"status":"pending","expires_at":"2099-01-01T00:00:00Z","poll_interval_seconds":1}""";
        handler.Reply(pending);
        handler.Reply(pending.Replace("pending", "approved"));
        handler.Reply(Tokens);
        var result = await accounts.LinkAsync(Server, new Reporter(value => Assert.Equal("ABCD-1234", value)));
        Assert.Equal("account-1", result.UserId);
        Assert.Equal(Server + "/v1/auth/tv-login/start", handler.Calls[1].Address);
        Assert.Equal(Server + "/v1/auth/tv-login/poll?code=ABCD-1234&device_nonce=a%2B%2Fb", handler.Calls[2].Address);
        Assert.Equal(handler.Calls[2], handler.Calls[3]);
        var exchange = handler.Calls[4];
        Assert.Equal(Server + "/v1/auth/tv-login/exchange", exchange.Address);
        Assert.Equal("a+/b", exchange.Data.GetProperty("device_nonce").GetString());
        Assert.Equal("ABCD-1234", exchange.Data.GetProperty("code").GetString());
    }

    [Fact]
    public async Task CancelledDeviceLoginStopsBeforePolling()
    {
        handler.Reply(Discovery);
        handler.Reply(Challenge);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            accounts.LinkAsync(Server, new Reporter(_ => cancel.Cancel()), cancel.Token));
        Assert.Equal(2, handler.Calls.Count);
    }

    [Fact]
    public async Task ExpiredDeviceLoginStopsBeforePolling()
    {
        handler.Reply(Discovery);
        handler.Reply(Challenge.Replace("2099", "2000"));
        await Assert.ThrowsAsync<AccountException>(() => accounts.LinkAsync(Server, new Reporter(_ => { })));
        Assert.Equal(2, handler.Calls.Count);
    }
}
