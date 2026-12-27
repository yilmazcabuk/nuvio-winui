using System.Collections.Frozen;
using Nuvio.Application.Accounts;
using Nuvio.Domain.Membership;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed partial class LegacyConnection : IMembershipRemote
    {
        public event Action? Invalidated;

        private sealed record AccessRow(string? Tier = null, string[]? Entitlements = null, string? UserId = null);
        private sealed record OverviewRow(
            string? Status = null, string? Tier = null, DateTimeOffset? VerifiedAt = null, DateTimeOffset? SupporterSince = null,
            bool? ProviderConnected = null, bool? HasSubscription = null, bool? SubscriptionAccessActive = null,
            string? SubscriptionStatus = null, string? Provider = null, string? MembershipLevel = null,
            DateTimeOffset? CurrentPeriodEnd = null, bool? CancelsAtPeriodEnd = null, bool? HasActiveGrant = null,
            bool? GrantIsLifetime = null, DateTimeOffset? GrantExpiresAt = null, string? GrantKind = null,
            string? GrantTier = null, string? GrantSource = null, bool? HasLifetimeGrant = null,
            string? LifetimeGrantTier = null, string? UserId = null);

        public async Task<MemberAccess> ReadMembershipAsync(CancellationToken ct)
        {
            var access = await RpcAsync<AccessRow[]>("get_my_member_access", new { }, ct).ConfigureAwait(false);
            var overview = await RpcAsync<OverviewRow[]>("get_my_membership_overview", new { }, ct).ConfigureAwait(false);
            if (access is not ([] or [{ }]) || overview is not ([] or [{ }])) throw InvalidResponse();

            var member = access.FirstOrDefault() ?? new AccessRow();
            var details = overview.FirstOrDefault() ?? new OverviewRow();
            if (member.UserId != null && member.UserId != UserId || details.UserId != null && details.UserId != UserId)
                throw InvalidResponse();
            var entitlements = (member.Entitlements ?? []).Select(ParseEntitlement)
                .OfType<CosmeticEntitlement>().ToFrozenSet();
            return new(Map(details), ParseTier(member.Tier), entitlements);
        }

        private static MemberTier? ParseTier(string? value) => value switch
        {
            "SUPPORTER" => MemberTier.Supporter,
            "SUPPORTER_PLUS" => MemberTier.SupporterPlus,
            _ => null
        };

        private static CosmeticEntitlement? ParseEntitlement(string? value) => value switch
        {
            "GOLD_THEME" => CosmeticEntitlement.GoldTheme,
            "JADE_THEME" => CosmeticEntitlement.JadeTheme,
            "ROSE_GOLD_THEME" => CosmeticEntitlement.RoseGoldTheme,
            "ARCTIC_BLUE_THEME" => CosmeticEntitlement.ArcticBlueTheme,
            "GRAPHITE_THEME" => CosmeticEntitlement.GraphiteTheme,
            "PROFILE_BACKGROUNDS" => CosmeticEntitlement.ProfileBackgrounds,
            "PROFILE_AVATARS" => CosmeticEntitlement.ProfileAvatars,
            _ => null
        };

        private static MembershipOverview Map(OverviewRow row)
        {
            bool grant = row.HasActiveGrant == true;
            bool lifetime = grant && row.HasLifetimeGrant == true;
            bool subscription = row.SubscriptionAccessActive == true;
            return new MembershipOverview
            {
                Status = row.Status ?? "inactive",
                Tier = ParseTier(row.Tier),
                VerifiedAt = row.VerifiedAt,
                SupporterSince = row.SupporterSince,
                ProviderConnected = row.ProviderConnected == true,
                HasSubscription = row.HasSubscription == true,
                SubscriptionActive = subscription,
                SubscriptionStatus = row.SubscriptionStatus,
                BillingProvider = row.Provider,
                MembershipLevel = ParseTier(row.MembershipLevel),
                CurrentPeriodEnd = row.CurrentPeriodEnd,
                CancelsAtPeriodEnd = subscription && row.CancelsAtPeriodEnd == true,
                HasActiveGrant = grant,
                GrantIsLifetime = grant && row.GrantIsLifetime == true,
                GrantExpiresAt = grant ? row.GrantExpiresAt : null,
                GrantKind = grant ? row.GrantKind : null,
                GrantTier = grant ? ParseTier(row.GrantTier) : null,
                GrantSource = grant ? row.GrantSource : null,
                HasLifetimeGrant = lifetime,
                LifetimeGrantTier = lifetime ? ParseTier(row.LifetimeGrantTier) : null
            };
        }
    }
}
