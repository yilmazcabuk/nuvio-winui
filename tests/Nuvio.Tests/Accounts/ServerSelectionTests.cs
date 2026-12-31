using Nuvio.Application.Accounts;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    [Fact]
    public async Task SelectionChecksTheCanonicalServerWithoutCredentials()
    {
        handler.Reply(Discovery);
        var selection = await accounts.SelectServerAsync("fixture.invalid/base/.well-known/nuvio/", true, false);
        Assert.Equal(Server, selection.Address);
        Assert.False(selection.IsLegacy);
        Assert.True(selection.SignupEnabled);
        Assert.Equal(new Call("GET", Server + "/.well-known/nuvio", null, null), Assert.Single(handler.Calls));
    }

    [Fact]
    public async Task FailedSwitchLeavesThePreviousSavedLoginIntact()
    {
        using var saved = new SavedAccount(client);
        await SaveThenCloseAsync(saved);
        var service = LegacyService(saved.Store);
        handler.Reply(Discovery.Replace(Server, "https://other.invalid"));
        await Assert.ThrowsAsync<AccountException>(() => service.SelectServerAsync(Server, false, true));
        handler.Reply(LegacyDiscovery);
        await Assert.ThrowsAsync<AccountException>(() => service.SelectServerAsync(Server, true, true));
        handler.Reply(Discovery.Replace("\"email_password_auth\":true", "\"email_password_auth\":false"));
        await Assert.ThrowsAsync<AccountException>(() => service.SelectServerAsync(Server, false, true));
        handler.Reply(Discovery);
        RotateTo(2);
        var restored = await service.RestoreAsync();
        Assert.Equal("account-1", restored!.UserId);
        await service.CloseAsync(restored);
    }

    [Fact]
    public async Task ExplicitSwitchClearsPreviousSignInBeforeAnyNewCredentialsAreEntered()
    {
        using var saved = new SavedAccount(client);
        await SaveThenCloseAsync(saved);
        var service = LegacyService(saved.Store);
        handler.Reply(LegacyDiscovery);
        var choice = await service.SelectServerAsync(Server, false, true);
        Assert.True(choice.IsLegacy);
        Assert.False(choice.SignupEnabled);
        Assert.Null(await service.RestoreAsync());
        Assert.Null(Assert.Single(handler.Calls).Body);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChangedBackendCannotReceiveCredentialsFromAnEarlierSelection(bool nativeFirst)
    {
        var service = LegacyService();
        handler.Reply(nativeFirst ? Discovery : LegacyDiscovery);
        var choice = await service.SelectServerAsync(Server, false, false);
        handler.Reply(nativeFirst ? LegacyDiscovery : Discovery);
        await Assert.ThrowsAsync<AccountException>(() =>
            service.LoginAsync(Server, "email", "password", false, selection: choice));
        Assert.All(handler.Calls, call => Assert.Equal("GET", call.Method));
    }

    [Fact]
    public async Task PasswordSignInMustStillBeEnabledAfterServerSelection()
    {
        handler.Reply(Discovery);
        var choice = await accounts.SelectServerAsync(Server, false, false);
        handler.Reply(Discovery.Replace("\"email_password_auth\":true", "\"email_password_auth\":false"));
        await Assert.ThrowsAsync<AccountException>(() =>
            accounts.LoginAsync(Server, "email", "password", false, selection: choice));
        Assert.Equal(2, handler.Calls.Count);
        Assert.All(handler.Calls, call => Assert.Equal(new Call("GET", Server + "/.well-known/nuvio", null, null), call));
    }

    [Theory]
    [InlineData("nuvio://auth/trakt?code=test")]
    [InlineData("nuvio://login/fixture.invalid")]
    [InlineData("https://fixture.invalid/?refresh_token=placeholder")]
    [InlineData("https://fixture.invalid/#access_token=placeholder")]
    public async Task CredentialsCannotBeSuppliedByAnAppUrl(string input)
    {
        await Assert.ThrowsAsync<AccountException>(() => accounts.SelectServerAsync(input, false, true));
        Assert.Empty(handler.Calls);
    }
}
