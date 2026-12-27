namespace Nuvio.Domain.Membership;

public enum MemberTier { Supporter, SupporterPlus }

public enum CosmeticEntitlement
{
    GoldTheme, JadeTheme, RoseGoldTheme, ArcticBlueTheme, GraphiteTheme, ProfileBackgrounds, ProfileAvatars
}

/// <summary>The overview describes billing and grants. Only the separate access response confers cosmetics.</summary>
public sealed record MembershipOverview
{
    public string Status { get; init; } = "inactive";
    public MemberTier? Tier { get; init; }
    public DateTimeOffset? VerifiedAt { get; init; }
    public DateTimeOffset? SupporterSince { get; init; }
    public bool ProviderConnected { get; init; }
    public bool HasSubscription { get; init; }
    public bool SubscriptionActive { get; init; }
    public string? SubscriptionStatus { get; init; }
    public string? BillingProvider { get; init; }
    public MemberTier? MembershipLevel { get; init; }
    public DateTimeOffset? CurrentPeriodEnd { get; init; }
    public bool CancelsAtPeriodEnd { get; init; }
    public bool HasActiveGrant { get; init; }
    public bool GrantIsLifetime { get; init; }
    public DateTimeOffset? GrantExpiresAt { get; init; }
    public string? GrantKind { get; init; }
    public MemberTier? GrantTier { get; init; }
    public string? GrantSource { get; init; }
    public bool HasLifetimeGrant { get; init; }
    public MemberTier? LifetimeGrantTier { get; init; }

    public bool ActiveAt(DateTimeOffset now)
    {
        if (Status != "active" || Tier == null) return false;
        if (HasActiveGrant && !GrantIsLifetime && !(GrantExpiresAt > now)) return false;
        if (SubscriptionActive && (CurrentPeriodEnd <= now || CancelsAtPeriodEnd && CurrentPeriodEnd == null)) return false;
        return true;
    }

    public DateTimeOffset VerificationDeadline(DateTimeOffset now)
    {
        var deadline = now.AddMinutes(15);
        if (HasActiveGrant && !GrantIsLifetime && GrantExpiresAt < deadline) deadline = GrantExpiresAt.Value;
        if (SubscriptionActive && CurrentPeriodEnd < deadline) deadline = CurrentPeriodEnd.Value;
        return deadline;
    }
}

public sealed record MemberAccess(MembershipOverview Overview, MemberTier? Tier,
    IReadOnlySet<CosmeticEntitlement> Entitlements)
{
    public bool Allows(CosmeticEntitlement value, DateTimeOffset now) =>
        Overview.ActiveAt(now) && Overview.Tier == Tier && Entitlements.Contains(value);
}
