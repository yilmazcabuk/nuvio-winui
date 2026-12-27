using System.Net;
using Nuvio.Application.Accounts;
using Nuvio.Domain.Membership;
using Nuvio.Infrastructure.Accounts;

namespace Nuvio.Tests.Accounts;

public sealed partial class NativeAccountTests
{
    private const string Access = """
        [{"tier":"SUPPORTER_PLUS","entitlements":["GOLD_THEME","GOLD_THEME","PROFILE_AVATARS","UNKNOWN"]}]
        """;
    private const string Grant = """
        [{"tier":"SUPPORTER_PLUS","status":"active","provider_connected":true,"has_active_grant":true,
          "grant_kind":"trial","grant_expires_at":"2030-01-01T00:05:00Z","grant_tier":"SUPPORTER_PLUS"}]
        """;
    private const string Lifetime = """
        [{"tier":"SUPPORTER_PLUS","status":"active","has_active_grant":true,
          "grant_is_lifetime":true,"has_lifetime_grant":true,"lifetime_grant_tier":"SUPPORTER_PLUS"}]
        """;

    private sealed class MemberClock : TimeProvider
    {
        private DateTimeOffset now = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private Alarm? alarm;
        public override DateTimeOffset GetUtcNow() => now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            alarm = new Alarm(now + dueTime, () => callback(state));

        public void Advance(TimeSpan step)
        {
            now += step;
            if (alarm != null && alarm.Due <= now && !alarm.Disposed) alarm.Fire();
        }

        private sealed class Alarm(DateTimeOffset due, Action fire) : ITimer
        {
            public DateTimeOffset Due => due;
            public bool Disposed { get; private set; }
            public void Fire() => fire();
            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
            public void Dispose() => Disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private AccountService MembershipService(MemberClock clock) =>
        new(new NativeAccountGateway(client, allowLegacy: true), clock);

    [Fact]
    public async Task LegacyMembershipExpiresAtGrantBoundaryWithAnExplicitSetOfCosmetics()
    {
        var clock = new MemberClock();
        var session = await LegacySignIn(MembershipService(clock));
        var membership = Assert.IsType<SessionMembership>(session.Membership);
        int changes = 0;
        membership.Changed += () => changes++;
        Assert.False(membership.Allows(CosmeticEntitlement.GoldTheme));
        handler.Reply(Access);
        handler.Reply(Grant);
        var result = await membership.RefreshAsync();
        Assert.Equal(Rpc + "get_my_member_access", handler.Calls[^2].Address);
        Assert.Equal(Rpc + "get_my_membership_overview", handler.Calls[^1].Address);
        Assert.True(result.ProviderConnected);
        Assert.Equal(MemberTier.SupporterPlus, result.GrantTier);
        Assert.True(membership.Allows(CosmeticEntitlement.GoldTheme));
        Assert.True(membership.Allows(CosmeticEntitlement.ProfileAvatars));
        Assert.False(membership.Allows(CosmeticEntitlement.JadeTheme));
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.False(membership.Allows(CosmeticEntitlement.GoldTheme));
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task LifetimeGrantsRequireFreshVerificationAndCannotSurviveLogout()
    {
        var clock = new MemberClock();
        var service = MembershipService(clock);
        var session = await LegacySignIn(service);
        var membership = Assert.IsType<SessionMembership>(session.Membership);
        handler.Reply(Access);
        handler.Reply(Lifetime);
        Assert.True((await membership.RefreshAsync()).HasLifetimeGrant);
        clock.Advance(TimeSpan.FromMinutes(14));
        Assert.True(membership.Allows(CosmeticEntitlement.GoldTheme));
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(membership.Allows(CosmeticEntitlement.GoldTheme));
        handler.Reply(Access);
        handler.Reply(Lifetime);
        await membership.RefreshAsync();
        handler.Reply("", HttpStatusCode.NoContent);
        await service.LogoutAsync(session);
        Assert.False(membership.Allows(CosmeticEntitlement.GoldTheme));
        await Assert.ThrowsAsync<AccountException>(() => membership.RefreshAsync());
        var next = await LegacySignIn(service);
        Assert.False(next.Membership!.Allows(CosmeticEntitlement.GoldTheme));
    }

    [Theory]
    [InlineData("[]", Grant)]
    [InlineData(Access, "[]")]
    [InlineData(Access, """[{"tier":"SUPPORTER","status":"active"}]""")]
    [InlineData(Access, """[{"tier":"SUPPORTER_PLUS","status":"inactive"}]""")]
    [InlineData(Access, """[{"tier":"SUPPORTER_PLUS","status":"active","has_active_grant":true}]""")]
    [InlineData(Access, """[{"tier":"SUPPORTER_PLUS","status":"active","has_active_grant":true,"grant_expires_at":"2029-12-01T00:00:00Z"}]""")]
    [InlineData(Access, """[{"tier":"SUPPORTER_PLUS","status":"active","subscription_access_active":true,"current_period_end":"2029-12-01T00:00:00Z"}]""")]
    public async Task MissingExpiredOrMismatchedMembershipCannotConferCosmetics(string access, string overview)
    {
        var session = await LegacySignIn(MembershipService(new MemberClock()));
        handler.Reply(access);
        handler.Reply(overview);
        await session.Membership!.RefreshAsync();
        Assert.False(session.Membership.Allows(CosmeticEntitlement.GoldTheme));
    }

    [Fact]
    public async Task LateMembershipVerificationCannotRestoreEntitlementsAfterLogout()
    {
        var service = MembershipService(new MemberClock());
        var session = await LegacySignIn(service);
        var membership = session.Membership!;
        handler.Reply(Access);
        handler.Reply(Grant);
        handler.Reply("", HttpStatusCode.NoContent);
        Task? signOut = null;
        handler.BeforeResponse = call =>
        {
            if (call.Address == Rpc + "get_my_membership_overview") signOut = service.LogoutAsync(session);
        };
        await Assert.ThrowsAsync<AccountException>(() => membership.RefreshAsync());
        await signOut!;
        Assert.False(membership.Allows(CosmeticEntitlement.GoldTheme));
    }

    [Fact]
    public async Task RotationAcrossAccountsImmediatelyRevokesVerifiedGrants()
    {
        var service = MembershipService(new MemberClock());
        var session = await LegacySignIn(service);
        var membership = session.Membership!;
        handler.Reply(Access);
        handler.Reply(Grant);
        await membership.RefreshAsync();
        handler.Reply("", HttpStatusCode.Unauthorized);
        handler.Reply(Tokens.Replace("account-1", "account-2"));
        await Assert.ThrowsAsync<AccountException>(() => service.ProfilesAsync(session));
        Assert.False(membership.Allows(CosmeticEntitlement.GoldTheme));
        await Assert.ThrowsAsync<AccountException>(() => membership.RefreshAsync());
    }

    [Fact]
    public async Task NativeSessionsNeverQuerySupabaseMembership()
    {
        var service = MembershipService(new MemberClock());
        handler.Reply(Discovery);
        handler.Reply(Tokens);
        var native = await service.LoginAsync(Server, "guest@example.invalid", "synthetic-password", false);
        Assert.Null(native.Membership);
        Assert.False(native.IsLegacy);
        Assert.All(handler.Calls, call => Assert.Null(call.ApiKey));
    }
}
