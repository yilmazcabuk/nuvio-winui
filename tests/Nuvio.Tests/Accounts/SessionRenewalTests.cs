using System.Net;
using Nuvio.Application.Accounts;
using Nuvio.Infrastructure.Accounts;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private sealed class AuthClock : TimeProvider
    {
        public long Seconds { get; set; }
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RotatesOnceBeforeExpiryOnTheNextOperation(bool legacy)
    {
        var clock = new AuthClock();
        var service = new AccountService(new NativeAccountGateway(client, allowLegacy: true, authClock: clock));
        handler.Reply(legacy ? LegacyDiscovery : Discovery);
        handler.Reply(Tokens);
        var session = await service.LoginAsync(Server, "email", "pw", false);
        clock.Seconds = 869;
        handler.Reply(Profiles);
        await service.ProfilesAsync(session);
        Assert.Equal("Bearer access", handler.Calls[^1].Auth);

        clock.Seconds = 870;
        RotateTo(2);
        handler.Reply(Profiles);
        handler.Reply(Profiles);
        await Task.WhenAll(service.ProfilesAsync(session), service.ProfilesAsync(session));
        var rotation = handler.Calls[3];
        Assert.Equal(Server + (legacy ? "/auth/v1/token?grant_type=refresh_token" : "/v1/auth/refresh"), rotation.Address);
        Assert.Null(rotation.Auth);
        Assert.Equal("refresh", rotation.Data.GetProperty("refresh_token").GetString());
        Assert.All(handler.Calls.Skip(4), call => Assert.Equal("Bearer access-2", call.Auth));
        Assert.Equal(6, handler.Calls.Count);
    }

    [Fact]
    public async Task CancellationDuringNativeRotationPersistsTheReplacementBeforeReturning()
    {
        using var saved = new SavedAccount(client);
        var clock = new AuthClock();
        var service = new AccountService(new NativeAccountGateway(client, saved.Store, authClock: clock));
        var session = await LoginAsync(service, remember: true);
        using var cancellation = new CancellationTokenSource();
        clock.Seconds = 901;
        RotateTo(2);
        handler.BeforeResponse = _ => cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ProfilesAsync(session, cancellation.Token));
        handler.BeforeResponse = null;
        await service.CloseAsync(session);
        handler.Reply(Discovery);
        RotateTo(3);
        var restored = await service.RestoreAsync();
        Assert.Equal("refresh-2", handler.Calls[^1].Data.GetProperty("refresh_token").GetString());
        await service.CloseAsync(restored!);
    }

    [Fact]
    public async Task LegacyTransientRenewalFailuresCanBeRetried()
    {
        var service = LegacyService();
        var session = await LegacySignIn(service);
        handler.Reply("", HttpStatusCode.Unauthorized);
        handler.Reply("", HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        handler.Reply("", HttpStatusCode.Unauthorized);
        RotateTo(2);
        handler.Reply(Profiles);
        await service.ProfilesAsync(session);
        Assert.Equal("Bearer access-2", handler.Calls[^1].Auth);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task RejectedLegacyRefreshStopsSubsequentRequests(HttpStatusCode status)
    {
        var service = LegacyService();
        var session = await LegacySignIn(service);
        handler.Reply("", HttpStatusCode.Unauthorized);
        handler.Reply("sensitive", status);
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        await service.LogoutAsync(session);
        Assert.Equal(4, handler.Calls.Count);
    }

    [Fact]
    public async Task LegacyLogoutRevokesOnlyTheCurrentDeviceAfterAccessExpiry()
    {
        var service = LegacyService();
        var session = await LegacySignIn(service);
        handler.Reply("", HttpStatusCode.Unauthorized);
        RotateTo(2);
        handler.Reply("", HttpStatusCode.NoContent);
        await service.LogoutAsync(session);
        Assert.Equal(Server + "/auth/v1/logout?scope=local", handler.Calls[^1].Address);
        Assert.Equal("Bearer access-2", handler.Calls[^1].Auth);
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
    }
}
