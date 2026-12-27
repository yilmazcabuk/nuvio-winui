using System.Net;
using System.Text.Json;
using Nuvio.Application.Accounts;
using Nuvio.Infrastructure.Accounts;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private sealed class SavedAccount(HttpClient client) : IDisposable
    {
        private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-auth-test-");
        public DpapiSessionStore Store => new(root.FullName);
        public AccountService Open() => new(new NativeAccountGateway(client, Store));
        public void Dispose() => root.Delete(recursive: true);
    }

    private async Task<IAccountSession> LoginAsync(AccountService service, bool remember = false, string response = Tokens)
    {
        handler.Reply(Discovery);
        handler.Reply(response);
        handler.Reply(Profiles);
        var entry = new AccountEntry(service);
        var result = await entry.SignInAsync(ct =>
            service.LoginAsync(Server, "guest@example.invalid", "synthetic-password", false, ct), remember, default);
        return result.Session;
    }

    private async Task SaveThenCloseAsync(SavedAccount account)
    {
        var service = account.Open();
        var session = await LoginAsync(service, remember: true);
        Assert.True(session.IsRemembered);
        await service.CloseAsync(session);
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        Assert.Equal(3, handler.Calls.Count);
        handler.Calls.Clear();
    }

    private void RotateTo(int number) =>
        handler.Reply(Tokens.Replace("access\"", $"access-{number}\"").Replace("refresh\"", $"refresh-{number}\""));

    [Fact]
    public async Task MemoryOnlyGatewayCannotWriteCredentials()
    {
        Assert.Null(await accounts.RestoreAsync());
        var session = await SignIn();
        await Assert.ThrowsAsync<AccountException>(() => accounts.RememberAsync(session));
        Assert.False(session.IsRemembered);
        handler.Reply("", HttpStatusCode.NoContent);
        await accounts.CloseAsync(session);
        Assert.Equal(Server + "/v1/auth/logout", handler.Calls[^1].Address);
        Assert.Null(await accounts.RestoreAsync());
    }

    [Fact]
    public async Task NewLoginWithoutOptInCanReplaceADifferentRememberedAccount()
    {
        using var account = new SavedAccount(client);
        await SaveThenCloseAsync(account);
        var service = account.Open();
        var session = await LoginAsync(service, remember: false, Tokens.Replace("account-1", "account-2"));
        Assert.False(session.IsRemembered);
        Assert.Null(await account.Open().RestoreAsync());
        handler.Reply("", HttpStatusCode.NoContent);
        await service.CloseAsync(session);
        Assert.Equal(Server + "/v1/auth/logout", handler.Calls[^1].Address);
        Assert.Null(await account.Open().RestoreAsync());
    }

    [Fact]
    public async Task FailedFreshProfileLookupRevokesOnlyTheNewAccount()
    {
        using var account = new SavedAccount(client);
        await SaveThenCloseAsync(account);
        var service = account.Open();
        var entry = new AccountEntry(service);
        handler.Reply(Discovery);
        handler.Reply(Tokens.Replace("account-1", "account-2").Replace("refresh\"", "other\""));
        handler.Reply("", HttpStatusCode.ServiceUnavailable);
        handler.Reply("", HttpStatusCode.NoContent);
        await Assert.ThrowsAsync<AccountException>(() => entry.SignInAsync(ct =>
            service.LoginAsync(Server, "guest@example.invalid", "synthetic-password", false, ct), false, default));
        Assert.Equal(Server + "/v1/auth/logout", handler.Calls[^1].Address);
        Assert.Equal("other", handler.Calls[^1].Data.GetProperty("refresh_token").GetString());

        handler.Reply(Discovery);
        RotateTo(2);
        handler.Reply(Profiles);
        var restored = await entry.RestoreAsync(default);
        Assert.NotNull(restored);
        Assert.Equal("account-1", restored.Session.UserId);
        Assert.Equal("refresh", handler.Calls[^2].Data.GetProperty("refresh_token").GetString());
        await entry.CloseAsync(restored.Session);
    }

    [Fact]
    public async Task FailedProfileLookupOnStartupKeepsTheRotatedSessionForRetry()
    {
        using var account = new SavedAccount(client);
        await SaveThenCloseAsync(account);
        var entry = new AccountEntry(account.Open());
        handler.Reply(Discovery);
        RotateTo(2);
        handler.Reply("", HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<AccountException>(() => entry.RestoreAsync(default));
        Assert.Equal(3, handler.Calls.Count);

        handler.Reply(Discovery);
        RotateTo(3);
        handler.Reply(Profiles);
        var retry = await entry.RestoreAsync(default);
        Assert.NotNull(retry);
        Assert.Equal("refresh-2", handler.Calls[^2].Data.GetProperty("refresh_token").GetString());
        Assert.True(retry.Session.IsRemembered);
        await entry.CloseAsync(retry.Session);
    }

    [Fact]
    public async Task OnlyTheOriginAccountIdAndRefreshCredentialAreSaved()
    {
        using var account = new SavedAccount(client);
        await SaveThenCloseAsync(account);
        using var lease = account.Store.Acquire();
        var json = JsonSerializer.Deserialize<JsonElement>((await lease.ReadAsync(default))!);
        Assert.Equal(["refresh_token", "server", "user_id"], json.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(Server, json.GetProperty("server").GetString());
        Assert.Equal("account-1", json.GetProperty("user_id").GetString());
        Assert.Equal("refresh", json.GetProperty("refresh_token").GetString());
    }

    [Fact]
    public async Task PersistsEveryRotationBeforeRetryingAnAuthorizedRequest()
    {
        using var account = new SavedAccount(client);
        await SaveThenCloseAsync(account);
        var service = account.Open();
        handler.Reply(Discovery);
        RotateTo(2);
        var session = (await service.RestoreAsync())!;
        Assert.True(session.IsRemembered);
        Assert.Equal("account-1", session.UserId);
        Assert.Equal(new Call("GET", Server + "/.well-known/nuvio", null, null), handler.Calls[0]);
        Assert.Equal(Server + "/v1/auth/refresh", handler.Calls[1].Address);
        Assert.Equal("refresh", handler.Calls[1].Data.GetProperty("refresh_token").GetString());

        // A second process cannot submit a duplicate refresh.
        await Assert.ThrowsAsync<AccountException>(() => account.Open().RestoreAsync());
        Assert.Equal(2, handler.Calls.Count);
        handler.Reply("", HttpStatusCode.Unauthorized);
        RotateTo(3);
        handler.Reply("", HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        Assert.Equal("Bearer access-2", handler.Calls[2].Auth);
        Assert.Equal("refresh-2", handler.Calls[3].Data.GetProperty("refresh_token").GetString());
        Assert.Equal("Bearer access-3", handler.Calls[4].Auth);
        await service.CloseAsync(session);

        var next = account.Open();
        handler.Reply(Discovery);
        RotateTo(4);
        var restored = (await next.RestoreAsync())!;
        Assert.Equal("refresh-3", handler.Calls[^1].Data.GetProperty("refresh_token").GetString());
        handler.Reply("", HttpStatusCode.NoContent);
        await next.LogoutAsync(restored);
        Assert.Equal("refresh-4", handler.Calls[^1].Data.GetProperty("refresh_token").GetString());
        Assert.Null(await account.Open().RestoreAsync());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.OK)]
    public async Task InvalidRefreshOrChangedAccountIsForgotten(HttpStatusCode status)
    {
        using var account = new SavedAccount(client);
        await SaveThenCloseAsync(account);
        handler.Reply(Discovery);
        handler.Reply(Tokens.Replace("account-1", "other"), status);
        Assert.Null(await account.Open().RestoreAsync());
        Assert.Null(await account.Open().RestoreAsync());
        Assert.Equal(2, handler.Calls.Count);
    }

    [Fact]
    public async Task ActiveRefreshRejectionAlsoInvalidatesLocalSession()
    {
        using var account = new SavedAccount(client);
        var service = account.Open();
        var session = await LoginAsync(service);
        await service.RememberAsync(session);
        handler.Reply("", HttpStatusCode.Unauthorized);
        handler.Reply("", HttpStatusCode.Unauthorized);
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        Assert.False(session.IsRemembered);
        Assert.Null(await account.Open().RestoreAsync());
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        await service.CloseAsync(session);
    }

    [Fact]
    public async Task FailedDiscoveryOrOfflineServerAllowsRetryWithoutRedirectingCredentials()
    {
        using var account = new SavedAccount(client);
        await SaveThenCloseAsync(account);
        handler.Reply(Discovery.Replace(Server, "https://different.invalid"));
        await Assert.ThrowsAsync<AccountException>(() => account.Open().RestoreAsync());
        Assert.Null(Assert.Single(handler.Calls).Body);
        handler.Reply(Discovery);
        handler.Reply("synthetic-private-body", HttpStatusCode.ServiceUnavailable);
        var error = await Assert.ThrowsAsync<AccountException>(() => account.Open().RestoreAsync());
        Assert.DoesNotContain("synthetic-private-body", error.ToString());
        handler.Reply(Discovery);
        RotateTo(2);
        var service = account.Open();
        var session = (await service.RestoreAsync())!;
        await service.CloseAsync(session);
        Assert.Equal("refresh", handler.Calls[^1].Data.GetProperty("refresh_token").GetString());
    }

    [Fact]
    public async Task AbortedRestoreReleasesTheLeaseWithoutReplayingAConsumedToken()
    {
        using var account = new SavedAccount(client);
        await SaveThenCloseAsync(account);
        var service = account.Open();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RestoreAsync(new CancellationToken(true)));
        Assert.Empty(handler.Calls);
        handler.Reply(Discovery);
        RotateTo(2);
        using var cancel = new CancellationTokenSource();
        handler.BeforeResponse = call =>
        {
            if (call.Address.EndsWith("/refresh", StringComparison.Ordinal)) cancel.Cancel();
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RestoreAsync(cancel.Token));
        handler.BeforeResponse = null;
        handler.Reply(Discovery);
        RotateTo(3);
        var restored = (await service.RestoreAsync())!;
        await service.CloseAsync(restored);
        Assert.Equal("refresh-2", handler.Calls[^1].Data.GetProperty("refresh_token").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LogoutAlwaysClearsSavedSignInBeforeNetworkRevocation(bool cancelled)
    {
        using var account = new SavedAccount(client);
        var service = account.Open();
        var session = await LoginAsync(service);
        await service.RememberAsync(session);
        if (cancelled)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.LogoutAsync(session, new CancellationToken(true)));
        else
        {
            handler.Reply("", HttpStatusCode.ServiceUnavailable);
            await Assert.ThrowsAsync<AccountException>(() => service.LogoutAsync(session));
            Assert.Equal(Server + "/v1/auth/logout", handler.Calls[^1].Address);
        }
        Assert.False(session.IsRemembered);
        Assert.Null(await account.Open().RestoreAsync());
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
    }
}
