using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    internal Button InfoButton => ReleaseInfo;
    internal Button UpdateButton => ReleaseAction;
    internal Button DismissButton => ReleaseClose;

    internal bool NoticeWithinBounds()
    {
        UpdateLayout();
        var origin = ReleaseBanner.TransformToVisual(this).TransformPoint(default);
        var start = Front.TransformToVisual(this).TransformPoint(default);
        return ReleaseBanner.ActualHeight >= 68 && Math.Abs(ReleaseBanner.ActualWidth - ActualWidth) < 1 &&
            start.Y >= origin.Y + ReleaseBanner.ActualHeight - 1 && ReleaseAction.ActualWidth >= 40 &&
            ReleaseClose.ActualWidth >= 40 && ReleaseLabel.ActualWidth > 0;
    }

    internal bool HasReleaseIndicator(string? version, bool showBanner = true) =>
        ReleaseBanner.Visibility == (version == null || !showBanner ? Visibility.Collapsed : Visibility.Visible) &&
        (version == null || !showBanner || ReleaseLabel.Text.Contains(version, StringComparison.Ordinal)) && Avatar.HasIndicator(version);
}

public sealed partial class ProfileButton
{
    internal MenuFlyoutItem SettingsItem => SettingsLink;
    internal bool HasIndicator(string? version)
    {
        var status = AutomationProperties.GetItemStatus(this);
        if (version == null)
            return UpdateDot.Visibility == Visibility.Collapsed && UpdatesLink.Visibility == Visibility.Collapsed &&
                string.IsNullOrEmpty(status) && string.IsNullOrEmpty(UpdatesLink.Text);
        return UpdateDot.Visibility == Visibility.Visible && UpdatesLink.Visibility == Visibility.Visible && status == UpdatesLink.Text &&
            status.Contains(version, StringComparison.Ordinal);
    }
}
