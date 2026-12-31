using System.Buffers.Text;
using System.Net;
using System.Text;
using System.Text.Json;
using Nuvio.Application.Accounts;
using Nuvio.Infrastructure.Accounts;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private const string PublicKey = "sb_publishable_synthetic-test-key";
    private const string LegacyDiscovery = """
        {"service":"nuvio","version":1,"self_hosted":true,"backend_url":"https://fixture.invalid/base",
         "publishable_key":"sb_publishable_synthetic-test-key","capabilities":{"email_password_auth":true}}
        """;
    private const string Rpc = Server + "/rest/v1/rpc/";

    private AccountService LegacyService(ISessionStore? store = null) =>
        new(new NativeAccountGateway(client, store, allowLegacy: true));

    private async Task<IAccountSession> LegacySignIn(AccountService service)
    {
        handler.Reply(LegacyDiscovery);
        handler.Reply(Tokens);
        return await service.LoginAsync(Server, "guest@example.invalid", "synthetic-password", false);
    }

    [Theory]
    [InlineData("sb_secret_example")]
    [InlineData("sb_publishable_")]
    [InlineData("sb_publishable_example\\nother")]
    [InlineData("secret")]
    [InlineData("foo.bar.baz")]
    [InlineData("e30.eyJyb2xlIjoiYW5vbiJ9.ZmFrZQ\\n")]
    [InlineData("")]
    public async Task LegacyDiscoveryRejectsUnsafeKeysBeforeLogin(string key)
    {
        handler.Reply(LegacyDiscovery.Replace(PublicKey, key));
        await Assert.ThrowsAsync<AccountException>(() => LegacyService().LoginAsync(Server, "email", "pw", false));
        Assert.Single(handler.Calls);
    }

    [Theory]
    [InlineData("{\"role\":\"service_role\"}", false)]
    [InlineData("{\"role\":\"service_role\",\"role\":\"anon\"}", false)]
    [InlineData("{\"role\":\"anon\"}", true)]
    public async Task LegacyJwtKeysMustBeUnambiguouslyAnonymous(string claims, bool allowed)
    {
        var key = "e30." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(claims)) + ".ZmFrZQ";
        handler.Reply(LegacyDiscovery.Replace(PublicKey, key));
        var gateway = new NativeAccountGateway(client, allowLegacy: true);
        if (!allowed)
            await Assert.ThrowsAsync<AccountException>(() => gateway.DiscoverAsync(Server, default));
        else
        {
            var endpoint = await gateway.DiscoverAsync(Server, default);
            Assert.True(endpoint.PasswordEnabled);
            Assert.False(endpoint.SignupEnabled);
            handler.Reply(Tokens);
            await endpoint.LoginAsync("email", "pw", false, default);
            Assert.Equal(key, handler.Calls[1].ApiKey);
        }
    }

    [Fact]
    public async Task LegacyRequiresOptInAndMatchingServerBeforeSendingPassword()
    {
        handler.Reply(LegacyDiscovery);
        await Assert.ThrowsAsync<AccountException>(() => accounts.LoginAsync(Server, "email", "pw", false));
        foreach (var address in new[] { "https://other.invalid/base", Server + "-other", "http://fixture.invalid/base" })
        {
            handler.Reply(LegacyDiscovery.Replace(Server, address));
            await Assert.ThrowsAsync<AccountException>(() => LegacyService().LoginAsync(Server, "email", "pw", false));
        }
        Assert.All(handler.Calls, call => Assert.Equal(new Call("GET", Server + "/.well-known/nuvio", null, null), call));
    }

    [Fact]
    public async Task NativeSessionsNeverSendLegacyApiKeys()
    {
        handler.Reply(Discovery);
        handler.Reply(Tokens);
        var native = await LegacyService().LoginAsync(Server, "guest@example.invalid", "synthetic-password", false);
        Assert.False(native.IsLegacy);
        Assert.All(handler.Calls, call => Assert.Null(call.ApiKey));
    }

    [Fact]
    public async Task LegacyNeverReceivesNativeSavedTokensOrLeavesThemBehindOnLogin()
    {
        using var saved = new SavedAccount(client);
        await SaveThenCloseAsync(saved);
        var service = LegacyService(saved.Store);
        handler.Reply(LegacyDiscovery);
        await Assert.ThrowsAsync<AccountException>(() => service.RestoreAsync());
        Assert.Single(handler.Calls);
        handler.Reply(LegacyDiscovery);
        handler.Reply(Tokens);
        handler.Reply(Profiles);
        var entry = await new AccountEntry(service).SignInAsync(
            ct => service.LoginAsync(Server, "email", "pw", false, ct), false, default);
        Assert.True(entry.Session.IsLegacy);
        Assert.False(entry.Session.IsRemembered);
        await Assert.ThrowsAsync<AccountException>(() => service.RememberAsync(entry.Session));
        Assert.Null(await saved.Open().RestoreAsync());
    }

    [Fact]
    public async Task LegacyChecksPinBeforeReadingPagedLibraryAndRevokesSnapshotAtLogout()
    {
        var service = LegacyService();
        var session = await LegacySignIn(service);
        var login = handler.Calls[1];
        Assert.Equal(Server + "/auth/v1/token?grant_type=password", login.Address);
        Assert.Equal("synthetic-password", login.Data.GetProperty("password").GetString());
        Assert.Null(login.Auth);
        handler.Reply(Profiles);
        var profile = (await service.ProfilesAsync(session))[1];
        handler.Reply("""[{"unlocked":false,"retry_after_seconds":9}]""");
        var denied = await Assert.ThrowsAsync<AccountException>(() => service.UnlockAsync(session, profile, "1111"));
        Assert.Contains("9 seconds", denied.Message);
        Assert.Equal(Rpc + "verify_profile_pin", handler.Calls[^1].Address);
        Assert.Equal("1111", handler.Calls[^1].Data.GetProperty("p_pin").GetString());
        Assert.Equal(2, handler.Calls[^1].Data.GetProperty("p_profile_id").GetInt32());

        handler.Reply("""[{"unlocked":true}]""");
        handler.Reply(Profiles);
        handler.Reply(JsonSerializer.Serialize(Enumerable.Range(1, 100)
            .Select(n => new { content_id = $"tt{n}", content_type = "movie", name = "Title" })));
        handler.Reply("""[{"content_id":"tt101","content_type":"series","name":"Last","runtime":"2:15","added_at":123,"profile_id":2}]""");
        handler.Reply(Profiles);
        var unlocked = await service.UnlockAsync(session, profile, "2222");
        var pages = handler.Calls.Where(call => call.Address == Rpc + "sync_pull_library").ToArray();
        Assert.Equal([0, 100], pages.Select(p => p.Data.GetProperty("p_offset").GetInt32()));
        Assert.All(pages, page => Assert.Equal(2, page.Data.GetProperty("p_profile_id").GetInt32()));
        Assert.Equal(101, unlocked.LegacyTitles.Count);
        Assert.Equal("2h 15m", unlocked.LegacyTitles[^1].Runtime);
        await Assert.ThrowsAsync<AccountException>(() => unlocked.GetCursorAsync(2, default));
        handler.Reply("", HttpStatusCode.NoContent);
        await service.LogoutAsync(session);
        Assert.Throws<AccountException>(() => unlocked.LegacyTitles);
        Assert.Equal(Server + "/auth/v1/logout?scope=local", handler.Calls[^1].Address);
        Assert.All(handler.Calls.Skip(1), call => Assert.Equal(PublicKey, call.ApiKey));
        Assert.All(handler.Calls.Skip(2), call => Assert.Equal("Bearer access", call.Auth));
    }

    [Fact]
    public async Task LegacyRejectsMissingPinPolicyCrossAccountRowsOrReplacedSlot()
    {
        var service = LegacyService();
        var session = await LegacySignIn(service);
        handler.Reply(Profiles.Replace("profile-2", "profile-1"));
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        handler.Reply(Profiles.Replace("\"pin_enabled\":false", "\"user_id\":\"other\",\"pin_enabled\":false"));
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        handler.Reply(Profiles.Replace(",\"pin_enabled\":false", ""));
        handler.Reply("[]");
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        handler.Reply(Profiles.Replace(",\"pin_enabled\":false", ""));
        handler.Reply("""[{"profile_index":1,"pin_enabled":true}]""");
        Assert.True((await service.ProfilesAsync(session))[0].PinEnabled);

        handler.Reply(Profiles);
        var unlocked = (await service.ProfilesAsync(session))[0];
        handler.Reply(Profiles);
        handler.Reply("[]");
        handler.Reply(Profiles.Replace("profile-1", "replacement"));
        await Assert.ThrowsAsync<AccountException>(() => service.UnlockAsync(session, unlocked, null));
    }

    [Theory]
    [InlineData("\"profile_index\":2")]
    [InlineData("\"profile_id\":2")]
    [InlineData("\"profile_index\":1,\"profile_id\":2")]
    [InlineData("\"profile_index\":2,\"profile_id\":1")]
    [InlineData("\"user_id\":\"other\"")]
    public async Task LegacyRejectsLibraryRowsFromADifferentOwner(string claim)
    {
        var service = LegacyService();
        var session = await LegacySignIn(service);
        handler.Reply(Profiles);
        var profile = (await service.ProfilesAsync(session))[0];
        handler.Reply(Profiles);
        handler.Reply($$"""[{"content_id":"tt1","content_type":"movie","name":"Other",{{claim}}}]""");
        await Assert.ThrowsAsync<AccountException>(() => service.UnlockAsync(session, profile, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LegacyRefreshBindsTheRotatedTokenToTheOriginalIdentity(bool changed)
    {
        var service = LegacyService();
        var session = await LegacySignIn(service);
        handler.Reply("", HttpStatusCode.Unauthorized);
        if (changed)
        {
            handler.Reply(Tokens.Replace("account-1", "different"));
            await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
            await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
            Assert.Equal(4, handler.Calls.Count);
        }
        else
        {
            RotateTo(2);
            handler.Reply(Profiles);
            Assert.Equal(2, (await service.ProfilesAsync(session)).Count);
            Assert.Equal("Bearer access-2", handler.Calls[^1].Auth);
        }
        var refresh = handler.Calls[3];
        Assert.Equal(Server + "/auth/v1/token?grant_type=refresh_token", refresh.Address);
        Assert.Null(refresh.Auth);
        Assert.Equal("refresh", refresh.Data.GetProperty("refresh_token").GetString());
    }
}
