using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;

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

    internal bool HasReleaseIndicator(string? version)
    {
        var status = AutomationProperties.GetItemStatus(Avatar);
        if (version == null)
            return UpdateDot.Visibility == Visibility.Collapsed && ReleaseBanner.Visibility == Visibility.Collapsed &&
                string.IsNullOrEmpty(status) &&
                UpdatesLink.Text == UiStrings.Current[LabelKey.ComposeSettingsRootCheckUpdatesTitle];
        return ReleaseBanner.Visibility == Visibility.Visible && ReleaseLabel.Text.Contains(version, StringComparison.Ordinal) &&
            UpdateDot.Visibility == Visibility.Visible && status == UpdatesLink.Text &&
            status.Contains(version, StringComparison.Ordinal);
    }
}
