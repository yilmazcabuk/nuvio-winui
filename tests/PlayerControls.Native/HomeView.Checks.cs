using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    internal bool HasReleaseIndicator(string? version)
    {
        var status = AutomationProperties.GetItemStatus(Avatar);
        if (version == null)
            return UpdateDot.Visibility == Visibility.Collapsed && string.IsNullOrEmpty(status) &&
                UpdatesLink.Text == UiStrings.Current[LabelKey.ComposeSettingsRootCheckUpdatesTitle];
        return UpdateDot.Visibility == Visibility.Visible && status == UpdatesLink.Text &&
            status.Contains(version, StringComparison.Ordinal);
    }
}
