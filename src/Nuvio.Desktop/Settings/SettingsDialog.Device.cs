using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Integration;
using Nuvio.Windows.Integration;

namespace Nuvio.Desktop.Settings;

internal sealed record DeviceSettings(WindowsPreferences Current, Func<WindowsPreferences, string?> Save,
    Func<WindowIcon, IReadOnlyList<ShortcutResult>>? UpdateShortcuts = null, LocalDiagnostics? Diagnostics = null,
    bool Sandbox = false, string? DiscordDefault = null);

public sealed partial class SettingsDialog
{
    private DeviceSettings? device;
    private readonly UpdatesPanel? updates;
    private DisclosureButton? expandedDevice;

    private WindowsPreferences WindowsDraft() => new(Tray.IsOn, icons.Value,
        Discord.IsOn ? ApplicationId.Text.Trim() : null, ReduceMotion.IsOn);

    private bool DeviceChanged => (device != null && WindowsDraft() != device.Current) || updates?.HasChanges == true;

    private void InitializeDevice()
    {
        if (updates != null)
        {
            UpdatesHost.Child = updates;
            updates.DraftChanged += UpdateDraftStatus;
            updates.InstallRequested += () =>
                LeaveSettings(UpdateOptions, SettingsDestination.Install, UiStrings.Current[LabelKey.ActionInstall]);
        }
        if (device == null) return;
        Tray.IsOn = device.Current.CloseToTray;
        Tray.IsEnabled = !device.Sandbox;
        ReduceMotion.IsOn = device.Current.ReduceMotion;
        Discord.IsOn = device.Current.DiscordApplicationId != null;
        ApplicationId.Text = device.Current.DiscordApplicationId ?? device.DiscordDefault ?? "";
        ApplicationId.Visibility = Show(Discord.IsOn);
        Tray.Toggled += (_, _) => UpdateDraftStatus();
        ReduceMotion.Toggled += (_, _) => UpdateDraftStatus();
        Discord.Toggled += (_, _) =>
        {
            ApplicationId.Visibility = Show(Discord.IsOn);
            WindowsWarning.Visibility = Visibility.Collapsed;
            UpdateDraftStatus();
            if (Discord.IsOn) ApplicationId.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        };
        ApplicationId.TextChanging += (_, _) =>
        {
            if (WindowsPreferences.IsApplicationId(ApplicationId.Text.Trim()))
                WindowsWarning.Visibility = Visibility.Collapsed;
            UpdateDraftStatus();
        };

        if (device.Diagnostics?.Read() is { } failure)
        {
            var heading = UiStrings.Current[failure.Source switch
            {
                FailureSource.Xaml => LabelKey.WindowsWindowError,
                FailureSource.BackgroundTask => LabelKey.WindowsTaskError,
                _ => LabelKey.WindowsProcessError
            }];
            var details = FormattableString.Invariant(
                $"0x{failure.Code:X8} · {failure.At.UtcDateTime:yyyy-MM-dd HH:mm} UTC · v{failure.Version}");
            // Keep the error code, timestamp and version together in right-to-left paragraphs.
            Report.Text = UiStrings.Current.IsRightToLeft ? $"{heading} \u2066{details}\u2069" : $"{heading} {details}";
            LastFailure.Visibility = Visibility.Visible;
        }
    }

    private void ToggleDevicePanel(object sender, RoutedEventArgs args)
    {
        var button = (DisclosureButton)sender;
        ExpandDevice(button.Expanded ? null : button);
        Preferences.UpdateLayout();
        if (button.Expanded) DesktopMotion.Reveal(button == WindowsOptions ? WindowsPanel : UpdatesHost);
        button.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
    }

    private void ExpandDevice(DisclosureButton? expanded)
    {
        if (string.IsNullOrWhiteSpace(SearchText)) expandedDevice = expanded;
        SetPanel(WindowsOptions, WindowsPanel);
        SetPanel(UpdateOptions, UpdatesHost);

        void SetPanel(DisclosureButton header, FrameworkElement panel)
        {
            var open = expanded == header && header.Visibility == Visibility.Visible;
            panel.Visibility = Show(open);
            header.SetExpanded(open);
            if (header.Content is SectionEntry entry && entry.Expanded != open)
                header.Content = entry with { Expanded = open };
        }
    }

    private void RevealDevice(DisclosureButton header, Control? focus = null)
    {
        if (confirming) RestoreEditor();
        if (PreviewingChanges) FinishPreview(restoreDraft: true);
        if (!string.IsNullOrEmpty(SearchText))
        {
            Search("");
            SearchContextChanged?.Invoke();
        }
        MarkSection(pages.First(page => page.Body == DevicePage).Link);
        ExpandDevice(header);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!header.IsLoaded) return;
            Preferences.UpdateLayout();
            (focus ?? header).Focus(FocusState.Keyboard);
            var issue = header == WindowsOptions ? (FrameworkElement)WindowsWarning : UpdatesHost;
            issue.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        });
    }

    private void WarnWindows(string message)
    {
        WindowsWarning.Text = message;
        WindowsWarning.Visibility = Visibility.Visible;
        FormFeedback.Announce(WindowsWarning);
    }

    private bool ValidateWindows()
    {
        if (device == null || !Discord.IsOn || WindowsPreferences.IsApplicationId(ApplicationId.Text.Trim())) return true;
        WarnWindows(UiStrings.Current[LabelKey.WindowsBadDiscordId]);
        RevealDevice(WindowsOptions, ApplicationId);
        return false;
    }

    private bool SaveDevice()
    {
        WindowsWarning.Visibility = Visibility.Collapsed;
        var choices = WindowsDraft();
        if (device != null && choices != device.Current)
        {
            string? notice;
            try
            {
                notice = device.Save(choices);
                device = device with { Current = choices };
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
                or System.Runtime.InteropServices.COMException)
            {
                notice = UiStrings.Current[LabelKey.WindowsSettingsFailed];
            }
            if (notice != null)
            {
                WarnWindows(notice);
                RevealDevice(WindowsOptions);
                return false;
            }
        }
        if (updates?.SaveDraft() == false)
        {
            RevealDevice(UpdateOptions);
            return false;
        }
        return true;
    }

    private void ClearLocalReport(object sender, RoutedEventArgs args)
    {
        try
        {
            device?.Diagnostics?.Clear();
            LastFailure.Visibility = Visibility.Collapsed;
            WindowsOptions.Focus(FocusState.Keyboard);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            WarnWindows(UiStrings.Current[LabelKey.WindowsClearFailed]);
        }
    }
}
