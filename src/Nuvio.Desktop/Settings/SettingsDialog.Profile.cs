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
        PlaceActions(TransferPill, available < 560, 2, width * .42);

        static void PlaceActions(FrameworkElement actions, bool below, int column, double maxWidth)
        {
            Grid.SetRow(actions, below ? 1 : 0);
            Grid.SetColumn(actions, below ? 0 : column);
            Grid.SetColumnSpan(actions, below ? column + 1 : 1);
            actions.MaxWidth = below ? double.PositiveInfinity : Math.Max(0, maxWidth);
            actions.Margin = below ? new Thickness(0, 12, 0, 0) : new Thickness(16, 0, 0, 0);
            actions.HorizontalAlignment = below && column == 1 ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        }
    }

    private void ProfileRowResized(object sender, SizeChangedEventArgs args)
    {
        // Keep the text and controls at full size when the decorative badge no longer fits.
        var row = (Grid)sender;
        row.Children[0].Visibility = Show(args.NewSize.Width >= 320 * DesktopMotion.SystemSettings.TextScaleFactor);
    }

    private sealed record ProfileFooter(Grid Commands, Button Save, Button Cancel, int TrailingColumn, Grid Caption, FrameworkElement Status);
    private ProfileFooter? profileFooter;

    private void SetUpProfileFooter()
    {
        if (DialogPresentation.Part(this, "CommandSpace") is not Grid commands || profileFooter?.Commands == commands) return;
        commands.MaxWidth = 520;
        // Leave the native button spans and column widths intact for the three-action confirmation.
        if (VisualTreeHelper.GetParent(commands) is not Grid host ||
            DialogPresentation.Part(commands, "PrimaryButton") is not Button save ||
            DialogPresentation.Part(commands, "CloseButton") is not Button cancel) return;
        var caption = (Grid)((DataTemplate)Resources["ProfileFooterCaption"]).LoadContent();
        Grid.SetRow(caption, Grid.GetRow(commands));
        host.Children.Add(caption);
        profileFooter = new(commands, save, cancel, Grid.GetColumn(cancel), caption, (FrameworkElement)caption.FindName("UnsavedChanges"));
    }

    private bool EditingProfile => !confirming && !PreviewingChanges && ProfilePage.Visibility == Visibility.Visible;

    private void ArrangeProfileFooter(bool compact)
    {
        if (profileFooter is not { } footer) return;
        var profile = EditingProfile;
        var width = Math.Min(compact ? 184 : 224, Pane.Width * .76);
        footer.Caption.Visibility = Show(profile);
        footer.Commands.Width = profile ? width : double.NaN;
        footer.Commands.ColumnSpacing = profile ? 6 : 0;
        footer.Commands.HorizontalAlignment = profile ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        Grid.SetColumn(footer.Cancel, profile ? 0 : footer.TrailingColumn);
        Grid.SetColumn(footer.Save, profile ? footer.TrailingColumn : 0);
        footer.Status.Margin = new Thickness(0, 0, width + 12, 0);
        UpdateProfileStatus();
    }

    private void UpdateProfileStatus()
    {
        if (profileFooter is { } footer)
            footer.Status.Visibility = Show(EditingProfile && (IconChanged || Draft() != opened));
    }
}
