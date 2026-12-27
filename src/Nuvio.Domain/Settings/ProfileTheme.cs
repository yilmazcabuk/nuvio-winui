using Nuvio.Domain.Membership;

namespace Nuvio.Domain.Settings;

public enum ProfileTheme { White, Crimson, Ocean, Violet, Emerald, Amber, Rose, Gold, Jade, RoseGold, ArcticBlue, Graphite }

public static class ThemeAccess
{
    // A saved or imported theme is a preference, never evidence of a grant.
    public static ProfileTheme Resolve(ProfileTheme theme, Func<CosmeticEntitlement, bool> allows) =>
        theme switch
        {
            ProfileTheme.White or ProfileTheme.Crimson or ProfileTheme.Ocean or ProfileTheme.Violet or
                ProfileTheme.Emerald or ProfileTheme.Amber or ProfileTheme.Rose => theme,
            ProfileTheme.Gold when allows(CosmeticEntitlement.GoldTheme) => theme,
            ProfileTheme.Jade when allows(CosmeticEntitlement.JadeTheme) => theme,
            ProfileTheme.RoseGold when allows(CosmeticEntitlement.RoseGoldTheme) => theme,
            ProfileTheme.ArcticBlue when allows(CosmeticEntitlement.ArcticBlueTheme) => theme,
            ProfileTheme.Graphite when allows(CosmeticEntitlement.GraphiteTheme) => theme,
            _ => ProfileTheme.White
        };

    public static ProfileTheme[] Available(Func<CosmeticEntitlement, bool> allows) =>
        Enum.GetValues<ProfileTheme>().Where(theme => Resolve(theme, allows) == theme).ToArray();
}
