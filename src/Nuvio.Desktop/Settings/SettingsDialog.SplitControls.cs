using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Nuvio.Desktop.Settings;

public sealed partial class SettingsDialog
{
    private void ArrangeProfile(double width)
    {
        var available = width / DesktopMotion.SystemSettings.TextScaleFactor;
        var narrow = available < 500;
        ProfileAvatar.Width = ProfileAvatar.Height = narrow ? 46 : 58;
        ProfileIdentity.Padding = narrow ? new Thickness(14, 10, 14, 10) : new Thickness(20, 16, 20, 16);
        ProfilePage.Spacing = FileActions.Spacing = narrow ? 8 : 12;
        TransferRow.Padding = ResetButton.Padding = narrow ? new Thickness(14, 10, 14, 10) : new Thickness(16, 14, 16, 14);
        PrivacyCard.Padding = narrow ? new Thickness(14, 0, 14, 0) : new Thickness(16, 4, 16, 4);
        // Frame the sunset between the identity and the account actions on the wide banner.
        ProfileScene.Margin = narrow ? new Thickness(0) : new Thickness(-0.32 * width, 0, 0, -20);
        PlaceActions(ProfileActions, narrow || (canSync && available < 610), 1, width * .52);
        PlaceActions(TransferPill, available < 560, 2, width * .42, stretchBelow: true);
    }

    private void ArrangeDevice(double width)
    {
        if (appIcons == null) return;
        var available = width / DesktopMotion.SystemSettings.TextScaleFactor;
        var narrow = available < 460;
        DeviceIcon.Width = DeviceIcon.Height = narrow ? 46 : 66;
        DeviceIdentity.Padding = narrow ? new Thickness(14, 12, 14, 12) : new Thickness(20, 16, 20, 16);
        DeviceScene.Margin = narrow ? new Thickness(0) : new Thickness(-width * .5, 0, 0, -26);
        PlaceActions(TaskbarPreview, narrow, 1, double.PositiveInfinity);
        ArrangeGrid(IconCards, available >= 550 ? 7 : available >= 280 ? 4 : available >= 210 ? 3 : 2, centerLastRow: true);
        ShortcutBadge.Visibility = Show(available >= 550);
        PlaceActions(Shortcuts, narrow, 2, width * .42);
    }

    private static void PlaceActions(FrameworkElement actions, bool below, int column, double maxWidth, bool stretchBelow = false)
    {
        Grid.SetRow(actions, below ? 1 : 0);
        Grid.SetColumn(actions, below ? 0 : column);
        Grid.SetColumnSpan(actions, below ? column + 1 : 1);
        actions.MaxWidth = below ? double.PositiveInfinity : Math.Max(0, maxWidth);
        actions.Margin = below ? new Thickness(0, 12, 0, 0) : new Thickness(16, 0, 0, 0);
        actions.HorizontalAlignment = below && !stretchBelow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
    }

    private void SettingsRowResized(object sender, SizeChangedEventArgs args)
    {
        // Keep the text and controls at full size when the decorative badge no longer fits.
        var row = (Grid)sender;
        row.Children[0].Visibility = Show(args.NewSize.Width >= 320 * DesktopMotion.SystemSettings.TextScaleFactor);
    }

    private sealed record SplitFooter(Grid Commands, Button Save, Button Cancel, int TrailingColumn, Grid Caption, FrameworkElement Status);
    private SplitFooter? splitFooter;

    private void SetUpSplitFooter()
    {
        if (DialogPresentation.Part(this, "CommandSpace") is not Grid commands || splitFooter?.Commands == commands) return;
        commands.MaxWidth = 520;
        // Leave the native button spans and column widths intact for the three-action confirmation.
        if (VisualTreeHelper.GetParent(commands) is not Grid host ||
            DialogPresentation.Part(commands, "PrimaryButton") is not Button save ||
            DialogPresentation.Part(commands, "CloseButton") is not Button cancel) return;
        var caption = (Grid)((DataTemplate)Resources["SplitFooterCaption"]).LoadContent();
        Grid.SetRow(caption, Grid.GetRow(commands));
        host.Children.Add(caption);
        splitFooter = new(commands, save, cancel, Grid.GetColumn(cancel), caption, (FrameworkElement)caption.FindName("UnsavedChanges"));
    }

    private bool EditingSplitPage => !confirming && !PreviewingChanges &&
        (ProfilePage.Visibility == Visibility.Visible || DevicePage.Visibility == Visibility.Visible);

    private void ArrangeSplitFooter(bool compact)
    {
        if (splitFooter is not { } footer) return;
        var split = EditingSplitPage || ConfirmingShortcuts;
        var width = Math.Min(compact || ConfirmingShortcuts ? 184 : 224, Pane.Width * .76);
        footer.Caption.Visibility = Show(EditingSplitPage);
        footer.Commands.Width = split ? width : double.NaN;
        footer.Commands.ColumnSpacing = split ? 6 : 0;
        footer.Commands.HorizontalAlignment = split ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        Grid.SetColumn(footer.Cancel, split ? 0 : footer.TrailingColumn);
        Grid.SetColumn(footer.Save, split ? footer.TrailingColumn : 0);
        footer.Status.Margin = new Thickness(0, 0, width + 12, 0);
        UpdateDraftStatus();
    }

    private void UpdateDraftStatus()
    {
        if (splitFooter is { } footer)
            footer.Status.Visibility = Show(EditingSplitPage && (IconChanged || Draft() != opened));
    }
}
