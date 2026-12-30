using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Windows.Integration;

namespace Nuvio.Desktop.Integration;

public sealed partial class WindowsDialog : ContentDialog
{
    private readonly Func<WindowsPreferences, string?> save;
    private readonly LocalDiagnostics diagnostics;
    private readonly WindowIcon icon;
    private static UiStrings Strings => UiStrings.Current;

    internal WindowsDialog(WindowsPreferences current, LocalDiagnostics diagnostics, bool sandbox, string? discordDefault,
        Func<WindowsPreferences, string?> save)
    {
        this.save = save;
        this.diagnostics = diagnostics;
        InitializeComponent();
        Home.ProfileDialogLayout.Apply(this, Editor);
        icon = current.Icon;
        Tray.IsChecked = current.CloseToTray;
        ReduceMotion.IsChecked = current.ReduceMotion;
        Tray.IsEnabled = !sandbox;
        Discord.IsChecked = current.DiscordApplicationId != null;
        ApplicationId.Text = current.DiscordApplicationId ?? discordDefault ?? "";
        if (diagnostics.Read() is { } failure)
        {
            var heading = Strings[failure.Source switch
            {
                FailureSource.Xaml => LabelKey.WindowsWindowError,
                FailureSource.BackgroundTask => LabelKey.WindowsTaskError,
                _ => LabelKey.WindowsProcessError
            }];
            var details = FormattableString.Invariant(
                $"0x{failure.Code:X8} · {failure.At.UtcDateTime:yyyy-MM-dd HH:mm} UTC · v{failure.Version}");
            // Keep the error code, timestamp and version together in right-to-left paragraphs.
            Report.Text = Strings.IsRightToLeft ? $"{heading} \u2066{details}\u2069" : $"{heading} {details}";
            LastFailure.Visibility = Visibility.Visible;
        }
    }

    private void ToggleDiscord(object sender, RoutedEventArgs args) =>
        ApplicationId.Visibility = Discord.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private WindowsPreferences Choices() => new(Tray.IsChecked == true, icon,
        Discord.IsChecked == true ? ApplicationId.Text.Trim() : null, ReduceMotion.IsChecked == true);

    private void Save(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var options = Choices();
        if (options.DiscordApplicationId is { } id && !WindowsPreferences.IsApplicationId(id))
        {
            args.Cancel = true;
            Alert(Strings[LabelKey.WindowsBadDiscordId]);
            ApplicationId.Focus(FocusState.Programmatic);
            return;
        }
        try
        {
            if (save(options) is not { } notice) return;
            args.Cancel = true;
            Alert(notice);
            CloseButtonText = Strings[LabelKey.ActionDone];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or System.Runtime.InteropServices.COMException)
        {
            args.Cancel = true;
            Alert(Strings[LabelKey.WindowsSettingsFailed]);
        }
    }

    private void Alert(string notice)
    {
        Warning.Text = notice;
        Warning.Visibility = Visibility.Visible;
        Warning.StartBringIntoView();
    }

    private void ClearReport(object sender, RoutedEventArgs args)
    {
        try
        {
            diagnostics.Clear();
            LastFailure.Visibility = Visibility.Collapsed;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Alert(Strings[LabelKey.WindowsClearFailed]);
        }
    }
}
