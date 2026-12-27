using System.Net;
using Nuvio.Application.Accounts;
using Nuvio.Domain.Accounts;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private const string Unlocked = """{"unlocked":true,"retry_after_seconds":0}""";

    private async Task<(IAccountSession Account, IReadOnlyList<AccountProfile> List)> ProfileListAsync(string body = Profiles)
    {
        var account = await SignIn();
        handler.Reply(body);
        var list = await accounts.ProfilesAsync(account);
        handler.Calls.Clear();
        return (account, list);
    }

    [Fact]
    public async Task CreatesOneProfileInFirstFreeSlotWithoutDroppingExistingOnes()
    {
        var sparse = Profiles.Replace("\"profile_index\":2", "\"profile_index\":3");
        var (account, _) = await ProfileListAsync(sparse);
        handler.Reply(sparse);
        handler.Reply(Profiles);
        await accounts.SaveProfileAsync(account, null, new("  Alex  ", "#00AACC"), null);
        var call = handler.Calls[^1];
        Assert.Equal(("PUT", Server + "/v1/profiles"), (call.Method, call.Address));
        var item = Assert.Single(call.Data.GetProperty("profiles").EnumerateArray());
        Assert.Equal(2, item.GetProperty("profile_index").GetInt32());
        Assert.Equal("Alex", item.GetProperty("name").GetString());
        Assert.Equal("#00AACC", item.GetProperty("avatar_color_hex").GetString());
        Assert.False(item.TryGetProperty("avatar_url", out _));
        Assert.False(item.TryGetProperty("profile_background_id", out _));
        Assert.Null(AccountProfile.AvailableSlot(Enumerable.Range(1, 6)
            .Select(slot => new AccountProfile(slot.ToString(), slot, "Guest", false)).ToArray()));
    }

    [Fact]
    public async Task EditingAProtectedIdentityPreservesInheritanceWithoutSendingSecrets()
    {
        var existing = Profiles.Replace("\"avatar_url\":null",
            "\"uses_primary_plugins\":true,\"uses_primary_addons\":true,\"avatar_url\":\"https://avatar.invalid/user\"");
        var (account, list) = await ProfileListAsync(existing);
        handler.Reply(existing);
        handler.Reply(Unlocked);
        handler.Reply(existing);
        await accounts.SaveProfileAsync(account, list[1], new("River", "#2468AB"), "0123");
        Assert.Equal(Server + "/v1/profiles/2/pin/verify", handler.Calls[1].Address);
        var item = Assert.Single(handler.Calls[2].Data.GetProperty("profiles").EnumerateArray());
        Assert.True(item.GetProperty("uses_primary_addons").GetBoolean());
        Assert.True(item.GetProperty("uses_primary_plugins").GetBoolean());
        Assert.False(item.TryGetProperty("avatar_url", out _));
        Assert.DoesNotContain("0123", item.ToString());
        await Assert.ThrowsAsync<AccountException>(() => accounts.LibraryAsync(account, list[0], null));
    }

    [Fact]
    public async Task AvatarCatalogUsesPublicApiAndSelectingAnImageReplacesTheOldUrl()
    {
        var (account, list) = await ProfileListAsync();
        handler.Reply("""
            [{"id":"sky","display_name":"Sky","storage_path":"sky/sky blue.png"},
             {"id":"ignored","display_name":"Other","storage_path":"../other"}]
            """);
        var avatar = Assert.Single(await accounts.AvatarsAsync(account));
        Assert.Null(handler.Calls[0].Auth);
        Assert.Equal(Server + "/v1/storage/avatars/sky/sky%20blue.png", avatar.Url);
        handler.Reply(Profiles);
        handler.Reply(Profiles);
        await accounts.SaveProfileAsync(account, list[0], new("Alex", "#ABCDEF", avatar), null);
        var row = handler.Calls[^1].Data.GetProperty("profiles")[0];
        Assert.Equal("sky", row.GetProperty("avatar_id").GetString());
        Assert.Null(row.GetProperty("avatar_url").GetString());
    }

    [Fact]
    public async Task NativeBackgroundCatalogIsOnDemandPublicAndVersioned()
    {
        var (account, _) = await ProfileListAsync();
        handler.Reply("""
            [{"id":"sky-lagoon","display_name":"Lagoon","storage_path":"sky/lagoon.jpg","asset_version":9},
             {"id":"sky-ember","display_name":"Ember","storage_path":"../invalid","asset_version":1}]
            """);
        var background = Assert.Single(await accounts.BackgroundsAsync(account));
        Assert.Equal(new Call("GET", Server + "/v1/backgrounds/catalog", null, null), Assert.Single(handler.Calls));
        Assert.Equal("Lagoon", background.Name);
        Assert.Equal(Server + "/v1/storage/membership-profile-backgrounds/sky/lagoon.jpg?v=9", background.Url);
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("reset")]
    [InlineData("replace")]
    public async Task ProfileEditOnlyChangesBackgroundWhenExplicitlySelected(string action)
    {
        var custom = Profiles.Replace("\"name\":\"Alex\"",
            "\"name\":\"Alex\",\"profile_background_url\":\"https://custom.invalid/photo\",\"profile_background_id\":null");
        var (account, profiles) = await ProfileListAsync(custom);
        Assert.Equal("https://custom.invalid/photo", profiles[0].ProfileBackgroundUrl);
        var identity = new ProfileIdentity("Renamed", "#BCAD22",
            Background: action == "replace" ? new("sky-ember", "Ember", "https://fixture.invalid/asset") : null,
            ResetBackground: action == "reset");
        handler.Reply(custom);
        handler.Reply(Profiles);
        await accounts.SaveProfileAsync(account, profiles[0], identity, null);
        var row = handler.Calls[^1].Data.GetProperty("profiles")[0];
        if (action == "keep")
        {
            Assert.False(row.TryGetProperty("profile_background_url", out _));
            Assert.False(row.TryGetProperty("profile_background_id", out _));
            return;
        }
        Assert.Null(row.GetProperty("profile_background_url").GetString());
        Assert.Equal(action == "reset" ? null : "sky-ember", row.GetProperty("profile_background_id").GetString());
        Assert.False(row.TryGetProperty("avatar_url", out _));
    }

    [Fact]
    public async Task StaleReusedOrUnverifiedSlotsAreNeverMutated()
    {
        var (account, list) = await ProfileListAsync();
        await Assert.ThrowsAsync<AccountException>(() => accounts.DeleteProfileAsync(account, list[0], null));
        await Assert.ThrowsAsync<AccountException>(() => accounts.DeleteProfileAsync(account, list[1] with { PinEnabled = false }, null));
        await Assert.ThrowsAsync<AccountException>(() => accounts.DeleteProfileAsync(account, list[1], "12x3"));
        await Assert.ThrowsAsync<AccountException>(() => accounts.ChangeProfilePinAsync(account, list[0], null, "１２３４"));
        Assert.Empty(handler.Calls);
        handler.Reply(Profiles);
        handler.Reply("""{"unlocked":false,"retry_after_seconds":25}""");
        var denied = await Assert.ThrowsAsync<AccountException>(() => accounts.DeleteProfileAsync(account, list[1], "0123"));
        Assert.Contains("25 seconds", denied.Message);
        handler.Reply(Profiles.Replace("profile-2", "other"));
        await Assert.ThrowsAsync<AccountException>(() => accounts.DeleteProfileAsync(account, list[1], "0123"));
        Assert.Equal(3, handler.Calls.Count);
        Assert.DoesNotContain(handler.Calls, call => call.Method == "DELETE");
    }

    [Fact]
    public async Task PinUpdateInvalidatesUnlockedCardsEvenIfTheServerReplyIsLost()
    {
        var (account, list) = await ProfileListAsync();
        handler.Reply(Profiles);
        handler.Reply("", HttpStatusCode.BadGateway);
        await Assert.ThrowsAsync<AccountException>(() => accounts.ChangeProfilePinAsync(account, list[0], null, "1234"));
        await Assert.ThrowsAsync<AccountException>(() => accounts.LibraryAsync(account, list[0], null));
        Assert.Equal(2, handler.Calls.Count);
    }

    [Theory]
    [InlineData("pin", "PUT", "/pin")]
    [InlineData("clear", "POST", "/pin/clear")]
    [InlineData("delete", "DELETE", "")]
    public async Task ProtectedChangesVerifyFirstAndRetainVerbAfterRefresh(string action, string method, string route)
    {
        var (account, list) = await ProfileListAsync();
        handler.Reply(Profiles);
        handler.Reply(Unlocked);
        handler.Reply("", HttpStatusCode.Unauthorized);
        handler.Reply(Tokens);
        handler.Reply("", HttpStatusCode.NoContent);
        if (action == "delete") await accounts.DeleteProfileAsync(account, list[1], "1234");
        else await accounts.ChangeProfilePinAsync(account, list[1], "1234", action == "clear" ? null : "0090");
        var call = handler.Calls[^1];
        Assert.Equal(method, call.Method);
        Assert.Equal(Server + "/v1/profiles/2" + route, call.Address);
        Assert.Equal(handler.Calls[2], call);
        if (action == "delete") Assert.Null(call.Body);
        else Assert.Equal("1234", call.Data.GetProperty("current_pin").GetString());
        if (action == "pin") Assert.Equal("0090", call.Data.GetProperty("new_pin").GetString());
    }
}
