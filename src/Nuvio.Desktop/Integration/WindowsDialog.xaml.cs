using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Windows.Integration;

namespace Nuvio.Desktop.Integration;

public sealed partial class WindowsDialog : ContentDialog
{
    private readonly Func<WindowsPreferences, string?> save;
    private readonly LocalDiagnostics diagnostics;

    internal WindowsDialog(WindowsPreferences current, LocalDiagnostics diagnostics, bool sandbox, string? discordDefault,
        Func<WindowsPreferences, string?> save)
    {
        this.save = save;
        this.diagnostics = diagnostics;
        InitializeComponent();
        Home.ProfileDialogLayout.Apply(this, Editor);
        foreach (var icon in Enum.GetValues<WindowIcon>())
            IconChoice.Items.Add(icon switch
            {
                WindowIcon.ArcticBlue => "Arctic blue",
                WindowIcon.RoseGold => "Rose gold",
                _ => icon.ToString()
            });
        IconChoice.SelectedIndex = (int)current.Icon;
        Tray.IsChecked = current.CloseToTray;
        Tray.IsEnabled = Shortcuts.IsEnabled = !sandbox;
        Discord.IsChecked = current.DiscordApplicationId != null;
        ApplicationId.Text = current.DiscordApplicationId ?? discordDefault ?? "";
        if (diagnostics.Description() is { } description)
        {
            Report.Text = description;
            LastFailure.Visibility = Visibility.Visible;
        }
    }

    private void ToggleDiscord(object sender, RoutedEventArgs args) =>
        ApplicationId.Visibility = Discord.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private WindowsPreferences Choices() => new(Tray.IsChecked == true, (WindowIcon)IconChoice.SelectedIndex,
        Discord.IsChecked == true ? ApplicationId.Text.Trim() : null);

    private void Save(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var options = Choices();
        if (options.DiscordApplicationId is { } id && !WindowsPreferences.IsApplicationId(id))
        {
            args.Cancel = true;
            Alert("Enter the numeric application ID from Discord, or turn off sharing.");
            ApplicationId.Focus(FocusState.Programmatic);
            return;
        }
        try
        {
            if (save(options) is not { } notice) return;
            args.Cancel = true;
            Alert(notice);
            CloseButtonText = "Done";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or System.Runtime.InteropServices.COMException)
        {
            args.Cancel = true;
            Alert("Could not apply these Windows settings. Check access to the app folder.");
        }
    }

    private void Alert(string notice)
    {
        Warning.Text = notice;
        Warning.Visibility = Visibility.Visible;
        Warning.StartBringIntoView();
    }

    private void UpdateShortcuts(object sender, RoutedEventArgs args)
    {
        if (!Shortcuts.IsEnabled) return;
        var results = ShortcutIcons.Apply(Choices());
        var count = results.Count(status => status == ShortcutResult.Updated);
        ShortcutStatus.Text = results.Contains(ShortcutResult.Denied)
            ? $"Updated {count}. Windows denied access to a shortcut."
            : results.Contains(ShortcutResult.Failed)
                ? $"Updated {count}. Some shortcuts could not be changed."
                : count == 0 ? "No matching shortcuts for this installation." : $"Updated {count} shortcuts.";
        ShortcutStatus.Visibility = Visibility.Visible;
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
            Alert("Could not clear the local report.");
        }
    }
}
