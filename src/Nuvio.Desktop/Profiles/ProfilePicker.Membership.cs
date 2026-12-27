using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Domain.Membership;

namespace Nuvio.Desktop.Profiles;

public sealed partial class ProfilePicker
{
    private ContentDialog? membershipDialog;

    private async void ShowMembership(object sender, RoutedEventArgs args)
    {
        if (!model.Available || membershipDialog != null || model.Membership is not { } membership) return;
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 24 };
        var dialog = membershipDialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Membership", Content = summary, RequestedTheme = ElementTheme.Dark,
            PrimaryButtonText = "Refresh", CloseButtonText = "Close"
        };
        var dispatcher = DispatcherQueue;
        MembershipOverview? overview = null;

        void Render()
        {
            if (dialog != membershipDialog || overview == null) return;
            var tier = overview.Tier == MemberTier.SupporterPlus ? "Supporter Plus" : "Supporter";
            List<string> lines = [overview.ActiveAt(DateTimeOffset.UtcNow) ? tier : "No active membership"];
            if (overview.SupporterSince is { } since) lines.Add($"Member since {since.ToLocalTime():d}");
            if (overview.HasActiveGrant)
            {
                if (overview.GrantIsLifetime) lines.Add("Lifetime grant");
                else if (overview.GrantExpiresAt is { } expires)
                    lines.Add($"Grant ends {expires.ToLocalTime():g}");
            }
            if (overview.SubscriptionActive && overview.CurrentPeriodEnd is { } end)
                lines.Add($"{(overview.CancelsAtPeriodEnd ? "Subscription ends" : "Current period ends")} {end.ToLocalTime():g}");
            if (overview.HasLifetimeGrant && !overview.GrantIsLifetime) lines.Add("Includes a lifetime grant");

            var verified = Enum.GetValues<CosmeticEntitlement>().Where(membership.Allows).Select(Label).ToArray();
            if (verified.Length > 0) lines.Add("\nVerified benefits\n" + string.Join(", ", verified));
            else if (overview.ActiveAt(DateTimeOffset.UtcNow)) lines.Add("\nNo benefits currently verified.");
            summary.Text = string.Join("\n", lines);
        }

        void Changed() => dispatcher.TryEnqueue(Render);
        async Task RefreshAsync()
        {
            dialog.IsPrimaryButtonEnabled = false;
            summary.Text = "Checking membership…";
            overview = await model.LoadMembershipAsync();
            if (dialog != membershipDialog) return;
            if (overview == null) summary.Text = "Could not verify your membership. Try refreshing.";
            else Render();
            dialog.IsPrimaryButtonEnabled = true;
        }

        dialog.Loaded += async (_, _) => await RefreshAsync();
        dialog.PrimaryButtonClick += async (_, e) => { e.Cancel = true; await RefreshAsync(); };
        membership.Changed += Changed;
        try { await dialog.ShowAsync(); }
        finally
        {
            membership.Changed -= Changed;
            membershipDialog = null;
        }
    }

    private static string Label(CosmeticEntitlement value) => value switch
    {
        CosmeticEntitlement.GoldTheme => "Gold",
        CosmeticEntitlement.JadeTheme => "Jade",
        CosmeticEntitlement.RoseGoldTheme => "Rose Gold",
        CosmeticEntitlement.ArcticBlueTheme => "Arctic Blue",
        CosmeticEntitlement.GraphiteTheme => "Graphite",
        CosmeticEntitlement.ProfileBackgrounds => "Profile backgrounds",
        CosmeticEntitlement.ProfileAvatars => "Profile avatars",
        _ => ""
    };
}
