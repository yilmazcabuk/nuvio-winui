using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Windows.Integration;
using Windows.Graphics;

namespace Nuvio.Desktop.Settings;

public sealed partial class SettingsDialog
{
    internal static async Task CheckPreferencesAsync(Window window, List<string> results)
    {
        Tracking.TrackingPanel.CheckSelection(results);
        Environment.SetEnvironmentVariable("NUVIO_TEST_PROFILE", Guid.NewGuid().ToString("N"));
        using var services = new DesktopServices();
        var profile = services.ForGuest(null);
        var caption = (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];
        var host = new Grid
        {
            FlowDirection = UiStrings.Current.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Loaded += (_, _) => ready.TrySetResult();
        window.Content = host;
        window.Activate();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var scale = host.XamlRoot.RasterizationScale;
        var savedIcon = WindowIcon.Original;
        caption.SetHeight(48);
        try
        {
            await ResizeWindow(1070);
            await CheckDialog(false, dismissOutside: true);
            Check(profile.Settings.Current == new ProfileSettings() && savedIcon == WindowIcon.Original,
                "Discard after an outside click leaves the profile and PC preferences unchanged");
            await CheckCommitAsync();
            await CheckPartialSaveAsync();
            await CheckDialog(false);
            Check(profile.Settings.Current is { ColorTheme: ProfileTheme.Ocean, StartFullscreen: true, RecentSearchesEnabled: true,
                HomeLayout: HomeLayout.Compact, DetailsLayout: DetailsLayout.Cinematic } && savedIcon == WindowIcon.Emerald,
                "Explicit Save keeps the edits from before the previews");
            await CheckDialog(true);
            Check(profile.Settings.Current == new ProfileSettings() && savedIcon == WindowIcon.Emerald, "Apply defaults resets only the profile, keeping the device icon");
        }
        finally { caption.SetHeight(0); }

        static bool OnlyPage(SettingsDialog dialog, FrameworkElement selected)
        {
            FrameworkElement[] pages = [dialog.AppearancePage, dialog.HomePage, dialog.PlaybackPage,
                dialog.ConnectionsPage, dialog.ProfilePage, dialog.DevicePage];
            return pages.All(page => page.Visibility == (page == selected ? Visibility.Visible : Visibility.Collapsed));
        }

        async Task SelectPage(SettingsDialog dialog, string heading, FrameworkElement page, Control firstSetting)
        {
            var link = dialog.sectionLinks.Single(item => Equals(item.Tag, heading));
            if (dialog.SectionPicker.Visibility == Visibility.Visible) dialog.SectionPicker.SelectedItem = link.Content;
            else Invoke(link);
            bool Ready() => dialog.currentSection == link && OnlyPage(dialog, page) &&
                ReferenceEquals(FocusManager.GetFocusedElement(host.XamlRoot), firstSetting);
            for (int i = 0; i < 80 && !Ready(); i++) await Task.Delay(25);
            Check(Ready(), $"Selecting {heading} displays just that page and focuses {firstSetting.Name}");
        }

        async Task CheckProfileLayout(SettingsDialog dialog, bool signedIn)
        {
            var status = signedIn ? LabelKey.SettingsProfileSignedIn : LabelKey.SettingsProfileLocal;
            var profileType = signedIn ? "Signed-in" : "Guest";
            Check(dialog.WatchingAs.Text == "Fixture" && dialog.ProfileStatus.Text == UiStrings.Current[status] &&
                dialog.Sync.Visibility == (signedIn ? Visibility.Visible : Visibility.Collapsed),
                $"{profileType} Profile shows the name, localized status and available account actions");

            foreach (var width in new[] { 1070, 420 })
            {
                if (Math.Abs(host.ActualWidth - width) > 1) await ResizeWindow(width);
                dialog.UpdateLayout();
                var save = Bounds(DialogPresentation.Part(dialog, "PrimaryButton")!);
                var cancel = Bounds(DialogPresentation.Part(dialog, "CloseButton")!);
                // Bounds are in the page's logical coordinates, including in right-to-left locales.
                Check(Beside(save, cancel) && save.Width >= 72 && cancel.Width >= 72 && save.X < cancel.X,
                    $"{profileType} footer keeps separate Save and Cancel buttons in reading order at {width}");
                var name = Bounds(dialog.WatchingAs);
                var actions = Bounds(dialog.ProfileActions);
                Check(Fits(dialog.WatchingAs, dialog.ProfileSummary) && Fits(dialog.ProfileStatus, dialog.ProfileSummary) &&
                    Fits(dialog.ProfileActions, dialog.ProfileSummary) && Fits(dialog.Session, dialog.ProfileActions) &&
                    (width == 420 ? actions.Y >= Bounds(dialog.ProfileStatus).Bottom - 1 : Beside(name, actions)),
                    $"{profileType} account actions fit beside or below the identity at {width}");
                if (signedIn)
                {
                    var session = Bounds(dialog.Session);
                    var sync = Bounds(dialog.Sync);
                    Check(Fits(dialog.Sync, dialog.ProfileActions) &&
                        (Beside(session, sync) || session.Bottom <= sync.Y + 1 || sync.Bottom <= session.Y + 1),
                        $"Sign out and Sync have separate targets at {width}");
                }
                Check(Fits(dialog.TransferPill, dialog.TransferRow) && Fits(dialog.ImportButton, dialog.TransferPill) &&
                    Fits(dialog.ExportButton, dialog.TransferPill) && Beside(Bounds(dialog.ImportButton), Bounds(dialog.ExportButton)),
                    $"{profileType} Import and Export share a horizontal control at {width}");
                Check(dialog.Preferences.ScrollableWidth < 1 && Fits(dialog.ResetButton, dialog.FileActions) &&
                    dialog.ResetButton.ActualWidth >= dialog.TransferRow.ActualWidth - 1 &&
                    Bounds(dialog.ResetButton).Y >= Bounds(dialog.TransferRow).Bottom - 1,
                    $"{profileType} Restore defaults fills its own row without horizontal scrolling at {width}");
            }
            await ResizeWindow(1070);

            global::Windows.Foundation.Rect Bounds(FrameworkElement child) => child.TransformToVisual(dialog.ProfilePage)
                .TransformBounds(new(0, 0, child.ActualWidth, child.ActualHeight));

            static bool Beside(global::Windows.Foundation.Rect a, global::Windows.Foundation.Rect b) =>
                (a.Right <= b.X + 1 || b.Right <= a.X + 1) && a.Y < b.Bottom && b.Y < a.Bottom;
        }

        static bool Fits(FrameworkElement child, FrameworkElement parent)
        {
            var bounds = child.TransformToVisual(parent).TransformBounds(new(0, 0, child.ActualWidth, child.ActualHeight));
            return child.Visibility == Visibility.Visible && bounds.Width > 0 && bounds.Height > 0 &&
                bounds.X >= -1 && bounds.Y >= -1 && bounds.Right <= parent.ActualWidth + 1 && bounds.Bottom <= parent.ActualHeight + 1;
        }

        async Task CheckDeviceLayout(SettingsDialog dialog, List<WindowIcon> shortcuts)
        {
            var draft = dialog.Draft();
            await Pick(dialog.IconCards, WindowIcon.Graphite);
            var graphite = UiStrings.Current[LabelKey.WindowsAppIconGraphite];
            Check(dialog.DeviceIconName.Text == graphite && dialog.IconHint.Text.Contains(graphite) &&
                dialog.DeviceIcon.Source == dialog.iconImages[WindowIcon.Graphite].Source &&
                dialog.TaskbarIcon.Source == dialog.DeviceIcon.Source && savedIcon == WindowIcon.Original &&
                DialogPresentation.Part(dialog, "UnsavedChanges")?.Visibility == Visibility.Visible,
                "On this PC previews Graphite in the banner, taskbar and shortcut hint before Save");

            foreach (var width in new[] { 1070, 420 })
            {
                if (width == 420) await ResizeWindow(width);
                dialog.UpdateLayout();
                var cards = dialog.IconCards.Children.Cast<ChoiceButton>().ToArray();
                var columns = width == 420 ? 4 : 7;
                Check(cards.Length == 7 && cards.All(card => Fits(card, dialog.IconCards)) &&
                    cards.Select(Grid.GetRow).SequenceEqual(Enumerable.Range(0, 7).Select(i => i / columns)) &&
                    dialog.Preferences.ScrollableWidth < 1,
                    $"All seven device icons fit in rows of up to {columns} at {width}");
                var commandRow = width == 420 ? 1 : 0;
                Check(Grid.GetRow(dialog.TaskbarPreview) == commandRow && Grid.GetRow(dialog.Shortcuts) == commandRow &&
                    Fits(dialog.DeviceIcon, dialog.DeviceBanner) && Fits(dialog.DeviceIconName, dialog.DeviceBanner) &&
                    Fits(dialog.TaskbarPreview, dialog.DeviceBanner) && Fits(dialog.TaskbarIcon, dialog.TaskbarPreview) &&
                    Fits(dialog.Shortcuts, dialog.ShortcutRow), $"The taskbar and shortcut action fit beside or below the text at {width}");
                Check(Fits(dialog.WindowsOptions, dialog.DeviceActions) && Fits(dialog.UpdateOptions, dialog.DeviceActions) &&
                    dialog.UpdateOptions.TransformToVisual(dialog.WindowsOptions).TransformPoint(default).Y >= dialog.WindowsOptions.ActualHeight - 1,
                    $"Windows and updates occupy separate rows at {width}");

                foreach (var header in new[] { dialog.WindowsOptions, dialog.UpdateOptions })
                {
                    Invoke(header);
                    for (int i = 0; i < 80 && !header.Expanded; i++) await Task.Delay(25);
                    dialog.UpdateLayout();
                    var windows = header == dialog.WindowsOptions;
                    Check(header.Expanded && dialog.WindowsOptions.Expanded != dialog.UpdateOptions.Expanded &&
                        dialog.Preferences.ScrollableWidth < 1 && dialog.icons.Value == WindowIcon.Graphite &&
                        (windows ? Fits(dialog.Tray, dialog.WindowsPanel) && Fits(dialog.Discord, dialog.WindowsPanel)
                            : Fits((ComboBox)dialog.updates!.FindName("Channel"), dialog.UpdatesHost)),
                        $"{header.Name} expands inline without horizontal scrolling or losing edits at {width}");
                }
                Invoke(dialog.UpdateOptions);
                for (int i = 0; i < 80 && dialog.UpdateOptions.Expanded; i++) await Task.Delay(25);
                Check(!dialog.UpdateOptions.Expanded, $"On this PC collapses the update options at {width}");

                // Cancel on desktop, then confirm in compact mode using only the recording callback.
                var update = width == 420;
                Invoke(dialog.Shortcuts);
                for (int i = 0; i < 80 && !dialog.confirming; i++) await Task.Delay(25);
                Check(dialog.confirming && dialog.returnTo == dialog.Shortcuts && shortcuts.Count == 0 &&
                    dialog.ShortcutPrompt.Visibility == Visibility.Visible && dialog.PendingIconName.Text.Contains(graphite) &&
                    dialog.PendingIcon.Source == dialog.DeviceIcon.Source,
                    $"Shortcut confirmation previews Graphite before updating at {width}");
                Invoke((Button)DialogPresentation.Part(dialog, update ? "PrimaryButton" : "CloseButton")!);
                for (int i = 0; i < 80 && (dialog.confirming || dialog.Shortcuts.FocusState == FocusState.Unfocused); i++) await Task.Delay(25);
                Check(!dialog.confirming && dialog.Shortcuts.FocusState != FocusState.Unfocused &&
                    dialog.icons.Value == WindowIcon.Graphite && savedIcon == WindowIcon.Original && dialog.Draft() == draft,
                    $"Leaving shortcut confirmation restores focus and preserves the unsaved window icon and profile at {width}");
                if (update)
                    Check(shortcuts is [WindowIcon.Graphite] && dialog.ShortcutStatus.Visibility == Visibility.Visible &&
                        dialog.ShortcutStatus.Text == UiStrings.Current[LabelKey.WindowsShortcutUpdated],
                        "Confirm updates only the selected shortcut icon and announces the result");
                else Check(shortcuts.Count == 0, "Cancel leaves shortcuts alone");
                // Focus returns before the native dialog has finished its layout transition.
                // Let the restored editor finish arranging before resizing the host window.
                await Task.Delay(200);
            }
            await ResizeWindow(1070);
        }

        async Task CheckCommitAsync()
        {
            var store = new PreferenceFixture();
            var settings = new ProfileSettingsService(store, store);
            await settings.LoadAsync();
            foreach (var action in new[] { "Cancel", "Hide", "Discard", "Retry" })
            {
                var dialog = new SettingsDialog(settings, new WindowsSettingsPicker(window.AppWindow.Id),
                    "Fixture", Visibility.Visible, true, default, null, "Add-ons", UiStrings.Current[LabelKey.SettingsAccountSignOut])
                    { XamlRoot = host.XamlRoot };
                var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                dialog.Opened += (_, _) => opened.TrySetResult();
                var showing = dialog.ShowDismissibleAsync();
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(250);
                var close = (Button)DialogPresentation.Part(dialog, "CloseButton")!;
                var save = (Button)DialogPresentation.Part(dialog, "PrimaryButton")!;
                if (action == "Cancel") DesignGallery.CheckHovers(dialog, "Settings", Check);
                Check(dialog.Rotate.IsOn && dialog.Interval.IsEnabled && dialog.PrimaryButtonText == UiStrings.Current[LabelKey.ActionSave] &&
                      dialog.CloseButtonText == UiStrings.Current[LabelKey.ActionCancel], $"Reopened preferences are unchanged before {action}");
                if (action == "Cancel")
                {
                    await SelectPage(dialog, nameof(ProfileSection), dialog.ProfilePage, dialog.RememberSearches);
                    var pending = DialogPresentation.Part(dialog, "UnsavedChanges");
                    Check(pending?.Visibility == Visibility.Collapsed, "Profile opens without a pending edit");
                    var initial = dialog.RememberSearches.IsOn;
                    dialog.RememberSearches.IsOn = !initial;
                    dialog.UpdateLayout();
                    Check(pending is { Visibility: Visibility.Visible, ActualWidth: > 0, ActualHeight: > 0 },
                        "Editing privacy shows the unsaved changes indicator");
                    dialog.RememberSearches.IsOn = initial;
                    Check(pending?.Visibility == Visibility.Collapsed, "Reverting privacy clears the unsaved changes indicator");
                    var interval = dialog.Interval.SelectedIndex;
                    dialog.Interval.SelectedIndex = interval == 0 ? 1 : 0;
                    Check(pending?.Visibility == Visibility.Visible, "Changing a Home picker marks the draft");
                    dialog.Interval.SelectedIndex = interval;
                    Check(pending?.Visibility == Visibility.Collapsed, "Reverting the picker clears the draft indicator");
                }
                await SelectPage(dialog, nameof(HomeSection), dialog.HomePage, dialog.homeLayouts.Current);
                dialog.Rotate.IsOn = false;
                Check(DialogPresentation.Part(dialog, "UnsavedChanges")?.Visibility == Visibility.Visible,
                    $"Home shows a pending rotation change before {action}");
                if (action is "Discard" or "Retry")
                    await SelectPage(dialog, nameof(ProfileSection), dialog.ProfilePage, dialog.RememberSearches);
                if (action == "Cancel") Invoke(close);
                if (action == "Hide") dialog.Hide();
                if (action == "Discard")
                {
                    await CheckProfileLayout(dialog, signedIn: true);
                    var editorSize = dialog.Pane.ActualSize;
                    Invoke(dialog.Session);
                    await Task.Delay(250);
                    Check(dialog.confirming && dialog.Destination == SettingsDestination.Account &&
                        close.FocusState != FocusState.Unfocused, "Sign out with edits offers Save or Discard and focuses Cancel");
                    var card = DialogPresentation.Part(dialog, "BackgroundElement")!;
                    bool ConfirmationActionsVisible() => new[] { "PrimaryButton", "SecondaryButton", "CloseButton" }
                        .All(name => DialogPresentation.Part(dialog, name) is
                            { Visibility: Visibility.Visible, ActualWidth: > 0, ActualHeight: > 0 });
                    Check(card.ActualWidth is > 0 and <= 517 && dialog.Pane.ActualHeight is > 0 and < 180 &&
                        dialog.Confirmation.ScrollableHeight < 1 && ConfirmationActionsVisible(),
                        "The unsaved changes prompt fits its message and all three actions");
                    await ResizeWindow(420, 380);
                    Check(card.ActualWidth <= host.ActualWidth - 15 && card.ActualHeight <= host.ActualHeight - caption.Inset.Top &&
                        dialog.Confirmation.ScrollableWidth < 1 && ConfirmationActionsVisible(),
                        "Compact confirmation keeps all three actions and the message within the window");
                    await ResizeWindow(1070);
                    Invoke(close);
                    await Task.Delay(250);
                    Check(!dialog.confirming && !dialog.Rotate.IsOn && dialog.Destination == SettingsDestination.None,
                        "Canceling sign out preserves the unsaved draft");
                    Check(dialog.Pane.ActualSize == editorSize && dialog.Sidebar.Visibility == Visibility.Visible,
                        "Canceling a resized confirmation restores the full Settings editor");
                    Invoke(dialog.Sync);
                    await Task.Delay(250);
                    Invoke((Button)DialogPresentation.Part(dialog, "SecondaryButton")!);
                }
                if (action == "Retry")
                {
                    store.Fail = true;
                    Invoke(save);
                    await Task.Delay(350);
                    Check(!showing.IsCompleted && dialog.Failure.Visibility == Visibility.Visible &&
                        dialog.PrimaryButtonText == UiStrings.Current[LabelKey.ActionRetry] &&
                        !dialog.Rotate.IsOn && !dialog.Interval.IsEnabled && !settings.HasPendingChanges && store.Saved == null,
                        "A failed save keeps the draft and leaves pending sync unchanged");
                    store.Fail = false;
                    Invoke(dialog.Sync);
                    await Task.Delay(250);
                    Invoke(save);
                }
                var result = await showing.WaitAsync(TimeSpan.FromSeconds(5));
                if (action == "Retry")
                    Check(result == ContentDialogResult.Primary && dialog.Destination == SettingsDestination.Sync &&
                        settings.HasPendingChanges && store.Saved is
                            { Value: { RotateFeatured: false, Sort: LibrarySort.TitleDescending, Filter: LibraryFilter.Unwatched } },
                        "Save before sync writes the draft and preserves the Library sort and filter");
                else
                    Check(!settings.HasPendingChanges && store.Saved == null && settings.Current.RotateFeatured &&
                        (action != "Discard" || dialog.Destination == SettingsDestination.Sync),
                        $"{action} leaves stored preferences and pending sync unchanged");
            }
        }

        async Task CheckPartialSaveAsync()
        {
            var store = new PreferenceFixture();
            var settings = new ProfileSettingsService(store, store);
            await settings.LoadAsync();
            var windows = new WindowsPreferences();
            var writes = 0;
            string? SaveWindows(WindowsPreferences choices)
            {
                if (++writes == 1) throw new IOException("Fixture");
                windows = choices;
                return null;
            }
            SettingsDialog CreateDialog() => new(settings, new WindowsSettingsPicker(window.AppWindow.Id),
                "Fixture", Visibility.Visible, true, default, null, "Add-ons", UiStrings.Current[LabelKey.SettingsAccountSignOut],
                new(windows, SaveWindows)) { XamlRoot = host.XamlRoot };

            var dialog = CreateDialog();
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Opened += (_, _) => opened.TrySetResult();
            var showing = dialog.ShowDismissibleAsync();
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(250);
            dialog.Rotate.IsOn = false;
            dialog.ReduceMotion.IsOn = true;
            var save = (Button)DialogPresentation.Part(dialog, "PrimaryButton")!;
            Invoke(save);
            for (int i = 0; i < 80 && (writes == 0 || dialog.saving); i++) await Task.Delay(25);
            Check(!showing.IsCompleted && dialog.ProfileSaved && store.Saved is { Value.RotateFeatured: false } &&
                !windows.ReduceMotion && dialog.WindowsWarning.Visibility == Visibility.Visible &&
                dialog.WindowsWarning.Text == UiStrings.Current[LabelKey.WindowsSettingsFailed] &&
                dialog.PrimaryButtonText == UiStrings.Current[LabelKey.ActionRetry] && OnlyPage(dialog, dialog.DevicePage),
                "A Windows failure after a profile write identifies the failed section and leaves it editable");
            var pending = DialogPresentation.Part(dialog, "UnsavedChanges")!;
            dialog.ReduceMotion.IsOn = false;
            Check(pending.Visibility == Visibility.Collapsed, "The committed profile change no longer counts as unsaved");
            dialog.Rotate.IsOn = true;
            Check(pending.Visibility == Visibility.Visible, "Restoring the original value edits the just-saved profile");
            dialog.ReduceMotion.IsOn = true;
            Invoke((Button)DialogPresentation.Part(dialog, "DialogBackdrop")!);
            await Task.Delay(250);
            Check(dialog.confirming && dialog.Destination == SettingsDestination.None,
                "A corrected draft can also be saved after an outside click");
            Invoke(save);
            Check(await showing.WaitAsync(TimeSpan.FromSeconds(5)) == ContentDialogResult.Primary &&
                writes == 2 && windows.ReduceMotion && store.Saved is { Value.RotateFeatured: true, Pending: PreferenceFields.RotateFeatured },
                "Retry writes the correction and keeps its sync field pending");

            await settings.LoadAsync();
            var reopened = CreateDialog();
            var reopenedReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            reopened.Opened += (_, _) => reopenedReady.TrySetResult();
            var reopenedShowing = reopened.ShowDismissibleAsync();
            await reopenedReady.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(250);
            Check(reopened.Rotate.IsOn && reopened.ReduceMotion.IsOn && settings.HasPendingChanges &&
                DialogPresentation.Part(reopened, "UnsavedChanges")?.Visibility == Visibility.Collapsed,
                "Reopened Settings agrees with the stored correction and has no unsaved draft");
            Invoke((Button)DialogPresentation.Part(reopened, "DialogBackdrop")!);
            Check(await reopenedShowing.WaitAsync(TimeSpan.FromSeconds(5)) == ContentDialogResult.None &&
                reopened.DismissedOutside() && writes == 2, "Outside click closes clean Settings without prompting or writing");
        }

        void CheckSharedFooter(SettingsDialog dialog)
        {
            var save = DialogPresentation.Part(dialog, "PrimaryButton")!;
            var cancel = DialogPresentation.Part(dialog, "CloseButton")!;
            var pending = DialogPresentation.Part(dialog, "UnsavedChanges")!;
            dialog.UpdateLayout();
            var original = dialog.currentSection!;
            var saveOrigin = save.TransformToVisual(dialog).TransformPoint(default);
            var cancelOrigin = cancel.TransformToVisual(dialog).TransformPoint(default);
            foreach (var link in dialog.sectionLinks)
            {
                dialog.Jump(link, focus: false);
                dialog.UpdateLayout();
                Check(save.TransformToVisual(dialog).TransformPoint(default).Equals(saveOrigin) &&
                    cancel.TransformToVisual(dialog).TransformPoint(default).Equals(cancelOrigin) &&
                    pending is { Visibility: Visibility.Visible, ActualWidth: > 0, ActualHeight: > 0 },
                    $"{link.Tag} keeps the same Save and Cancel targets and shows the pending theme edit");
            }
            dialog.Jump(original, focus: false);
        }

        async Task CheckSourceActions(SettingsDialog dialog)
        {
            var draft = dialog.Draft();
            var close = (Button)DialogPresentation.Part(dialog, "CloseButton")!;
            dialog.Search(UiStrings.Current[LabelKey.AddonsConfigure]);
            Check(dialog.ConnectionsPage.Visibility == Visibility.Visible && dialog.SourceGroup.Visibility == Visibility.Visible &&
                dialog.Provider.Visibility == Visibility.Visible,
                "The previous add-on action label still finds the new Sources section");
            foreach (var (label, button, destination) in new[]
            {
                (LabelKey.ComposeSettingsPageAddons, dialog.Provider, SettingsDestination.Addons),
                (LabelKey.ComposeSettingsPagePlugins, dialog.Plugins, SettingsDestination.Plugins),
                (LabelKey.ComposeSettingsPageMediaServers, dialog.Servers, SettingsDestination.Servers)
            })
            {
                dialog.Search(UiStrings.Current[label]);
                dialog.SubmitSearch();
                for (int i = 0; i < 80 && button.FocusState == FocusState.Unfocused; i++) await Task.Delay(25);
                Check(dialog.currentSection?.Tag as string == nameof(ConnectionsSection) &&
                    dialog.SourcesSection.Visibility == Visibility.Visible && dialog.TrackingArea.Visibility == Visibility.Collapsed &&
                    dialog.SourceGroup.Visibility == Visibility.Visible &&
                    dialog.SourceActions.Children.OfType<Button>().Where(b => b.Visibility == Visibility.Visible).SequenceEqual(new[] { button }) &&
                    button.FocusState != FocusState.Unfocused, $"Localized Settings search isolates and focuses {destination}");
                Invoke(button);
                for (int i = 0; i < 80 && !dialog.confirming; i++) await Task.Delay(25);
                Check(dialog.confirming && dialog.Destination == destination && dialog.PendingAction.Text == UiStrings.Current[label],
                    $"{destination} requests a decision before leaving Settings with unsaved edits");
                Invoke(close);
                for (int i = 0; i < 80 && (dialog.confirming || button.FocusState == FocusState.Unfocused); i++) await Task.Delay(25);
                Check(!dialog.confirming && dialog.Destination == SettingsDestination.None &&
                    dialog.Draft() == draft && button.FocusState != FocusState.Unfocused,
                    $"Canceling {destination} restores the Settings draft and action focus");
            }
        }

        async Task CheckDialog(bool apply, bool dismissOutside = false)
        {
            var shortcuts = new List<WindowIcon>();
            IReadOnlyList<ShortcutResult> RecordShortcut(WindowIcon icon)
            {
                shortcuts.Add(icon);
                return new[] { ShortcutResult.Updated };
            }

            using var updates = new Integration.UpdatesPanel(services.Updates, false, inline: true);
            var dialog = new SettingsDialog(profile.Settings, new WindowsSettingsPicker(window.AppWindow.Id),
                "Fixture", Visibility.Collapsed, true, default, profile.Tracking, UiStrings.Current[LabelKey.AddonsConfigure],
                UiStrings.Current[LabelKey.WindowsBackToSignIn],
                new(new(Icon: savedIcon), choices => { savedIcon = choices.Icon; return null; }, dismissOutside ? null : RecordShortcut), updates)
                { XamlRoot = host.XamlRoot };
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Opened += (_, _) => opened.TrySetResult();
            var showing = dialog.ShowDismissibleAsync();
            try
            {
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(400);
                Check(dialog.Pane.Height <= host.XamlRoot.Size.Height - 48 - 144 + 1 &&
                      DialogPresentation.Part(dialog, "BackgroundElement")?.Margin.Top == 48,
                    "Settings reserves the native caption area");
                if (!apply)
                {
                    Check(dialog.sectionLinks.Length == 6 && OnlyPage(dialog, dialog.AppearancePage) &&
                        dialog.FindName("SortOrder") == null && dialog.FindName("WatchFilter") == null,
                        "Settings opens on Appearance with six pages and leaves sorting and filtering in Library");
                    Check(dialog.SectionRail.ActualHeight > 0 && dialog.SectionRail.ActualWidth > dialog.Links.ActualWidth &&
                        ReferenceEquals(dialog.SectionRail.Background, App.Current.Resources["ElevatedSurface"]) &&
                        dialog.currentSection is { Selected: true } activePage &&
                        ReferenceEquals(activePage.Background, App.Current.Resources["Accent"]) &&
                        ReferenceEquals(activePage.Foreground, App.Current.Resources["AccentForeground"]),
                        "The solid Settings rail encloses the section buttons and highlights the current page in the profile accent");
                    Invoke(dialog.ThemePicker);
                    await Task.Delay(200);
                    Check(dialog.ThemeCards.Visibility == Visibility.Visible && dialog.ThemeCards.Children.Count == 12 &&
                          dialog.ThemeCards.ColumnDefinitions.Count == 4, "Theme picker expands to show all twelve palettes");
                    await Pick(dialog.ThemeCards, ProfileTheme.Ocean);
                    Check(dialog.themes.Current.Label == dialog.CurrentTheme.Text, "Theme button reflects the preview selection");
                    if (dismissOutside) CheckSharedFooter(dialog);
                    Invoke(dialog.ThemePicker);
                    await Task.Delay(120);
                    await Pick(dialog.DetailsLayouts, DetailsLayout.Cinematic);
                    await SelectPage(dialog, nameof(DeviceSection), dialog.DevicePage, dialog.icons.Current);
                    Check(dialog.IconCards.Children.Count == 7 && dialog.Shortcuts.IsEnabled != dismissOutside,
                        "All icons are offered and the shortcut action requires an updater");
                    for (int i = 0; i < 80 && dialog.iconImages.Values.Any(picture => picture.Source == null); i++) await Task.Delay(25);
                    if (!dismissOutside) await CheckDeviceLayout(dialog, shortcuts);
                    await Pick(dialog.IconCards, WindowIcon.Emerald);
                    Check(dialog.iconImages.Values.All(picture => picture.Source is Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap) &&
                        dialog.TaskbarIcon.Source == dialog.iconImages[WindowIcon.Emerald].Source && dialog.DeviceIcon.Source == dialog.TaskbarIcon.Source &&
                        dialog.ShortcutStatus.Visibility == Visibility.Collapsed && savedIcon == WindowIcon.Original,
                        "Selecting Emerald refreshes both previews and clears any previous shortcut result without saving");
                    if (dismissOutside)
                    {
                        var card = DialogPresentation.Part(dialog, "BackgroundElement")!;
                        var backdrop = (Button)DialogPresentation.Part(dialog, "DialogBackdrop")!;
                        Check(card.TransformToVisual(dialog).TransformPoint(default).Y >= 48 &&
                            backdrop.ActualWidth > card.ActualWidth, "The entire Settings card clears the caption buttons");
                        var draft = dialog.Draft();
                        Invoke(backdrop);
                        await Task.Delay(250);
                        Check(!showing.IsCompleted && dialog.confirming && dialog.Destination == SettingsDestination.None &&
                            dialog.PendingAction.Text == UiStrings.Current[LabelKey.SettingsUnsavedChanges] &&
                            dialog.PendingScope.Text.Contains(dialog.DeviceSection.Text) &&
                            dialog.PendingScope.Text.Contains(UiStrings.Current[LabelKey.SettingsProfilePreferences]) &&
                            !dialog.DismissedOutside(), "Outside click asks before discarding profile and device edits");
                        Invoke((Button)DialogPresentation.Part(dialog, "CloseButton")!);
                        await Task.Delay(250);
                        Check(!dialog.confirming && dialog.Draft() == draft && dialog.icons.Value == WindowIcon.Emerald,
                            "Cancel returns to the complete Settings draft");
                        Invoke(backdrop);
                        await Task.Delay(250);
                        Invoke((Button)DialogPresentation.Part(dialog, "SecondaryButton")!);
                        Check(await showing.WaitAsync(TimeSpan.FromSeconds(5)) == ContentDialogResult.Secondary,
                            "Discard explicitly abandons the draft after an outside click");
                        return;
                    }
                    await SelectPage(dialog, nameof(HomeSection), dialog.HomePage, dialog.homeLayouts.Current);
                    await Pick(dialog.HomeLayouts, HomeLayout.Compact);
                    Check(dialog.ContinueWatchingSection.Visibility == Visibility.Visible,
                        "Home includes Continue Watching preferences");
                    await SelectPage(dialog, nameof(ProfileSection), dialog.ProfilePage, dialog.RememberSearches);
                    Check(dialog.ProfileSummary.Visibility == Visibility.Visible &&
                        dialog.PrivacySection.Visibility == Visibility.Visible && dialog.FileActions.Visibility == Visibility.Visible,
                        "Profile groups account actions, privacy and settings files");
                    await CheckProfileLayout(dialog, signedIn: false);
                    dialog.RememberSearches.IsOn = true;
                    await SelectPage(dialog, nameof(DeviceSection), dialog.DevicePage, dialog.icons.Current);
                    Check(dialog.UpdateOptions.Visibility == Visibility.Visible, "Device includes Windows and updates");
                    await SelectPage(dialog, nameof(PlaybackSection), dialog.PlaybackPage, dialog.Fullscreen);
                    dialog.Fullscreen.IsOn = true;
                    await SelectPage(dialog, nameof(AppearanceSection), dialog.AppearancePage, dialog.navigation.Current);
                    dialog.Search(UiStrings.Current[LabelKey.ThemeOcean]);
                    dialog.SubmitSearch();
                    await Task.Delay(200);
                    Check(dialog.ThemeCards.Visibility == Visibility.Visible && dialog.themes.Current.FocusState != FocusState.Unfocused,
                        "A palette search expands and focuses its card");
                    dialog.Search(dialog.SubtitleLabel.Text.ToUpperInvariant());
                    dialog.UpdateLayout();
                    Check(OnlyPage(dialog, dialog.PlaybackPage) && dialog.sectionLinks.Length == 1 &&
                        dialog.sectionLinks[0].Tag as string == nameof(PlaybackSection),
                        "Searching from Appearance brings up the matching Playback page and link");
                    dialog.SubmitSearch();
                    await Task.Delay(300);
                    Check(ReferenceEquals(FocusManager.GetFocusedElement(host.XamlRoot), dialog.SubtitleLanguage),
                        "Enter focuses the matching preference");
                    var languages = dialog.SubtitleLanguage;
                    var selected = languages.SelectedIndex;
                    languages.IsDropDownOpen = true;
                    try
                    {
                        for (int i = 0; i < 80 && languages.ContainerFromIndex(selected) is not ComboBoxItem { ActualHeight: >= 40 }; i++)
                            await Task.Delay(25);
                        Check(languages.Items.Count > 12 && languages.ContainerFromIndex(selected) is ComboBoxItem row &&
                              DialogPresentation.Part(row, "SelectionMark")?.Opacity == 1,
                            "The language dropdown marks its current choice in a long list");
                    }
                    finally { languages.IsDropDownOpen = false; }
                    Check(languages.SelectedIndex == selected, "Closing the language dropdown preserves the draft");
                    dialog.Search("Windows");
                    Check(dialog.WindowsOptions.Visibility == Visibility.Visible && dialog.DevicePage.Visibility == Visibility.Visible,
                        "Windows is discoverable in profile settings");
                    dialog.Search("tray");
                    dialog.SubmitSearch();
                    await Task.Delay(250);
                    Check(dialog.WindowsOptions.Expanded && dialog.Tray.FocusState != FocusState.Unfocused,
                        "Searching tray expands Windows and focuses the notification area control");
                    dialog.Search(UiStrings.Current[LabelKey.SettingsAppearanceReduceMotion]);
                    dialog.SubmitSearch();
                    Check(dialog.WindowsOptions.Expanded && dialog.ReduceMotion.FocusState != FocusState.Unfocused,
                        "Localized motion search focuses Reduce motion in Windows");
                    dialog.Search(UiStrings.Current[LabelKey.UpdatesChannelTitle]);
                    dialog.SubmitSearch();
                    await Task.Delay(250);
                    Check(dialog.UpdateOptions.Expanded && ((ComboBox)updates.FindName("Channel")).FocusState != FocusState.Unfocused,
                        "Localized update channel search focuses the channel picker");
                    dialog.Search(dialog.PrivacySection.Text);
                    dialog.SubmitSearch();
                    await Task.Delay(250);
                    Check(dialog.ProfilePage.Visibility == Visibility.Visible && dialog.RememberSearches.IsOn &&
                        dialog.RememberSearches.FocusState != FocusState.Unfocused && dialog.FileActions.Visibility == Visibility.Collapsed,
                        "Privacy search focuses the edited Profile preference and hides unrelated file actions");
                    dialog.Search(UiStrings.Current[LabelKey.SettingsExport]);
                    dialog.SubmitSearch();
                    for (int i = 0; i < 80 && dialog.ExportButton.FocusState == FocusState.Unfocused; i++) await Task.Delay(25);
                    Check(dialog.ExportButton.FocusState != FocusState.Unfocused && dialog.TransferRow.Visibility == Visibility.Visible &&
                        dialog.TransferDivider.Visibility == Visibility.Collapsed && dialog.ResetButton.Visibility == Visibility.Collapsed,
                        "Searching for Export focuses its half of the transfer control and hides the reset row");
                    await CheckSourceActions(dialog);
                    var tracking = (FrameworkElement)dialog.Tracker.Child;
                    var mdbList = (Button)tracking.FindName("MdbList");
                    dialog.Search("MDBList");
                    dialog.SubmitSearch();
                    for (int i = 0; i < 80 && mdbList.FocusState == FocusState.Unfocused; i++) await Task.Delay(25);
                    Check(mdbList.FocusState != FocusState.Unfocused && dialog.SourceGroup.Visibility == Visibility.Collapsed &&
                        ((Button)tracking.FindName("Trakt")).Visibility == Visibility.Collapsed,
                        "Searching for a tracker focuses its row and hides unrelated services and sources");
                    dialog.Search("no-such-setting-032");
                    Check(dialog.NoResults.Visibility == Visibility.Visible && dialog.sectionLinks.Length == 0 &&
                        dialog.SectionRail.Visibility == Visibility.Collapsed && dialog.ClearSearch.Visibility == Visibility.Visible,
                        "An unmatched setting leaves no phantom sections");
                    dialog.UpdateLayout();
                    DesignGallery.CheckHover(dialog.ClearSearch, "Clear settings search", Check);
                    Invoke(dialog.ClearSearch);
                    await Task.Delay(250);
                    Check(dialog.NoResults.Visibility == Visibility.Collapsed && dialog.sectionLinks.Length == 6 &&
                        OnlyPage(dialog, dialog.AppearancePage) && dialog.Fullscreen.IsOn && dialog.RememberSearches.IsOn &&
                        dialog.themes.Value == ProfileTheme.Ocean && dialog.homeLayouts.Value == HomeLayout.Compact,
                        "Clearing Settings search restores Appearance and keeps edits across pages");
                    await SelectPage(dialog, nameof(PlaybackSection), dialog.PlaybackPage, dialog.Fullscreen);
                    // Exercise the modal search box and its built-in clear command.
                    var search = caption.DialogSearch?.Field ?? throw new InvalidOperationException("Missing Settings search");
                    search.SetTarget(dialog);
                    var query = (TextBox)search.FindName("Query");
                    query.Focus(FocusState.Keyboard);
                    query.Text = "Windows";
                    var clear = (Button)DialogPresentation.Part(query, "DeleteButton")!;
                    for (int i = 0; i < 80 && (dialog.SearchText != "Windows" || clear.ActualWidth == 0); i++) await Task.Delay(25);
                    Check(dialog.SearchText == "Windows" && clear.Visibility == Visibility.Visible &&
                        dialog.PlaybackPage.Visibility == Visibility.Collapsed && dialog.DevicePage.Visibility == Visibility.Visible,
                        "Typing in Settings filters out Playback and shows Device");
                    DesignGallery.CheckHover(clear, "Clear modal query", Check);
                    Invoke(clear);
                    for (int i = 0; i < 80 && dialog.SearchText != ""; i++) await Task.Delay(25);
                    Check(query.Text == "" && dialog.SearchText == "" && OnlyPage(dialog, dialog.PlaybackPage) &&
                        dialog.currentSection?.Tag as string == nameof(PlaybackSection),
                        "Clearing the modal search restores the active Playback page");
                    caption.SetHeight(0);
                    await Task.Delay(200);
                    Check(Math.Abs(dialog.Pane.Height - (host.XamlRoot.Size.Height - 144)) < 1,
                        "The open settings form follows caption height changes");
                    caption.SetHeight(48);
                    await SelectPage(dialog, nameof(ConnectionsSection), dialog.ConnectionsPage, dialog.Provider);
                    var connections = dialog.currentSection!;
                    Check(dialog.SourcesSection.Visibility == Visibility.Visible && dialog.TrackingArea.Visibility == Visibility.Visible,
                        "Connections groups source management and tracking");
                    Check(Grid.GetColumn(dialog.TrackingArea) == 1 && Grid.GetRow(dialog.TrackingArea) == 0 &&
                        Math.Abs(dialog.SourceGroup.ActualWidth - dialog.TrackingArea.ActualWidth) <= 1,
                        "Desktop Connections pairs Sources and Tracking in equal columns");
                    foreach (var provider in new[] { "Trakt", "Simkl", "MdbList" })
                    {
                        var row = (Button)tracking.FindName(provider);
                        var name = AutomationProperties.GetName(row);
                        Check(row.Visibility == Visibility.Visible && name.Contains(provider, StringComparison.OrdinalIgnoreCase) &&
                            name.Contains(UiStrings.Current[LabelKey.ServersConnect]),
                            $"The {provider} row announces its name and available action");
                    }
                    var trakt = (Button)tracking.FindName("Trakt");
                    var editor = (Border)DialogPresentation.Part(dialog, "Editor")!;
                    Invoke(trakt);
                    for (int i = 0; i < 80 && editor.Visibility != Visibility.Visible; i++) await Task.Delay(25);
                    dialog.UpdateLayout();
                    Check(editor.Visibility == Visibility.Visible && mdbList.Visibility == Visibility.Visible &&
                        Math.Abs(editor.ActualWidth - dialog.ConnectionGroups.ActualWidth) <= 1,
                        "The tracking editor spans both lists and keeps the other services available");
                    var secretField = (PasswordBox)DialogPresentation.Part(editor, "Secret")!;
                    Check(Grid.GetColumn(secretField) == 1 && Grid.GetRow(secretField) == 0,
                        "Desktop Connections places the Trakt credentials side by side");
                    dialog.Search("MDBList");
                    Check(editor.Visibility == Visibility.Collapsed, "A filtered-out tracking form takes no space");
                    dialog.Search("");
                    Check(editor.Visibility == Visibility.Visible, "Clearing a filter restores the selected tracking form");
                    await ResizeWindow(540);
                    Check(Grid.GetColumn(dialog.TrackingArea) == 0 && Grid.GetRow(dialog.TrackingArea) == 1 &&
                        dialog.ConnectionsSection.Visibility == Visibility.Collapsed && editor.Visibility == Visibility.Visible,
                        "Compact Connections stacks the groups under the picker and preserves the open editor");
                    Check(Grid.GetColumn(secretField) == 0 && Grid.GetRow(secretField) == 1 && Grid.GetColumnSpan(secretField) == 2,
                        "Compact Connections stacks the Trakt credentials at full width");
                    Invoke(trakt);
                    for (int i = 0; i < 80 && editor.Visibility != Visibility.Collapsed; i++) await Task.Delay(25);
                    Check(editor.Visibility == Visibility.Collapsed, "Choosing the current tracker closes its editor");
                    Check(dialog.SectionPicker.Visibility == Visibility.Visible && OnlyPage(dialog, dialog.ConnectionsPage) &&
                        dialog.SectionPicker.SelectedItem == connections.Content, "Narrowing Settings keeps Connections selected");
                    // A later navigation can supersede the pick before the ComboBox callback runs.
                    dialog.SectionPicker.SelectedIndex = 0;
                    dialog.Jump(connections, focus: false);
                    await Task.Yield();
                    Check(dialog.currentSection == connections && dialog.SectionPicker.SelectedItem == connections.Content,
                        "A queued pick does not override a newer page selection");
                    await SelectPage(dialog, nameof(AppearanceSection), dialog.AppearancePage, dialog.navigation.Current);
                    await SelectPage(dialog, nameof(ConnectionsSection), dialog.ConnectionsPage, dialog.Provider);
                    Check(dialog.Plugins.Visibility == Visibility.Visible && dialog.Servers.Visibility == Visibility.Visible,
                        "Compact Connections navigation keeps all source actions available");
                    // The editor scrolls into view when expanded. Measure hover bounds after returning to the first row.
                    bool FirstSourceVisible()
                    {
                        var top = dialog.Provider.TransformToVisual(dialog.Preferences).TransformPoint(default).Y;
                        return top >= -1 && top + dialog.Provider.ActualHeight <= dialog.Preferences.ViewportHeight + 1;
                    }
                    for (int i = 0; i < 80 && !FirstSourceVisible(); i++) await Task.Delay(25);
                    Check(FirstSourceVisible(), "Reopening Connections shows the first source");
                    DesignGallery.CheckHovers(dialog, "Compact settings", Check);
                    dialog.Search("no-such-setting-032");
                    Check(dialog.SectionPicker.Visibility == Visibility.Collapsed && dialog.SettingsTitle.Visibility == Visibility.Visible,
                        "Compact search with no results replaces the empty section picker with the title");
                }
                dialog.Search((string)dialog.ResetButton.Content);
                dialog.SubmitSearch();
                for (int i = 0; i < 80 && dialog.ResetButton.FocusState == FocusState.Unfocused; i++) await Task.Delay(25);
                Check(dialog.ResetButton.FocusState != FocusState.Unfocused && dialog.TransferRow.Visibility == Visibility.Collapsed &&
                    dialog.TransferDivider.Visibility == Visibility.Collapsed,
                    "Searching for Restore defaults focuses the reset row without the transfer control");
                Invoke(dialog.ResetButton);
                await Task.Delay(350);
                Check(dialog.SearchText.Length == 0 && dialog.sectionLinks.Length == 4 &&
                    dialog.sectionLinks.All(link => link.Tag as string is not (nameof(ConnectionsSection) or nameof(DeviceSection))) &&
                    dialog.FileActions.Visibility == Visibility.Collapsed,
                    "Reset from filtered Settings clears the query and keeps unavailable actions hidden");
                Check(dialog.PrimaryButtonText == UiStrings.Current[LabelKey.SettingsApplyDefaults] &&
                    dialog.SaveHint.Text.Contains(dialog.AppearanceSection.Text) &&
                    dialog.SaveHint.Text.Contains(dialog.PlaybackSection.Text) &&
                    dialog.SaveHint.Text.Contains(dialog.PrivacySection.Text),
                    "Reset preview names only affected groups and requires Apply");
                if (!apply)
                {
                    dialog.Hide();
                    await Task.Delay(350);
                    Check(!showing.IsCompleted && !dialog.PreviewingChanges && dialog.Fullscreen.IsOn &&
                        dialog.sectionLinks.Length == 6 && dialog.RememberSearches.IsOn && profile.Settings.Current == new ProfileSettings(),
                        "Cancel reset restores the earlier draft without committing it");
                    var previous = dialog.Draft();
                    var imported = new ProfileSettings(Sort: LibrarySort.TitleAscending, Filter: LibraryFilter.Watched);
                    dialog.Preview(imported, LabelKey.SettingsApplyImport, UiStrings.Current[LabelKey.SettingsReviewImport]);
                    await Task.Delay(250);
                    Check(dialog.Draft() == imported &&
                        dialog.SaveHint.Text.Contains(LibraryOptions.SortChoices.Single(choice => choice.Value == imported.Sort).Label) &&
                        dialog.SaveHint.Text.Contains(LibraryOptions.FilterChoices.Single(choice => choice.Value == imported.Filter).Label),
                        "Import previews disclose Library sort and filter changes without duplicate editors");
                    Invoke((Button)DialogPresentation.Part(dialog, "CloseButton")!);
                    await Task.Delay(350);
                    Check(!showing.IsCompleted && dialog.Draft() == previous && !dialog.PreviewingChanges &&
                        OnlyPage(dialog, dialog.ProfilePage) && dialog.ImportButton.FocusState != FocusState.Unfocused &&
                        profile.Settings.Current == new ProfileSettings(), "Cancel import restores the earlier draft without committing it");
                }
                Invoke((Button)DialogPresentation.Part(dialog, "PrimaryButton")!);
                await showing.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                if (!showing.IsCompleted && (dialog.PreviewingChanges || dialog.confirming)) dialog.Hide();
                if (!showing.IsCompleted) dialog.Hide();
                await showing.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }

        async Task Pick<T>(Grid group, T value) where T : struct, Enum
        {
            var options = group.Children.Cast<ChoiceButton>().ToList();
            var choice = options.Single(card => card.Name == group.Name + value);
            Invoke(choice);
            for (int i = 0; i < 80 && !choice.Selected; i++) await Task.Delay(25);
            Check(choice.Selected && options.Count(item => item.Selected) == 1 &&
                  AutomationProperties.GetName(choice).Contains(choice.Label), $"Visual picker selects only {choice.Name}");
        }

        static void Invoke(Button button) =>
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

        async Task ResizeWindow(int width, int height = 590)
        {
            window.AppWindow.ResizeClient(new SizeInt32((int)(width * scale), (int)(height * scale)));
            bool Resized() => Math.Abs(host.ActualWidth - width) <= 1 && Math.Abs(host.ActualHeight - height) <= 1;
            for (int i = 0; i < 100 && !Resized(); i++) await Task.Delay(25);
            Check(Resized(), $"Settings host resized to {width} × {height} (got {host.ActualWidth} × {host.ActualHeight})");
            host.UpdateLayout();
        }

        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            results.Add(name);
        }
    }

    private sealed class PreferenceFixture : IProfileSettingsStore, IProfileSettingsRemote
    {
        public bool Fail { get; set; }
        public ProfileSettingsState? Saved { get; private set; }
        public Task<ProfileSettingsState?> ReadAsync(CancellationToken ct) =>
            Task.FromResult<ProfileSettingsState?>(Saved ?? new(new(Sort: LibrarySort.TitleDescending, Filter: LibraryFilter.Unwatched)));
        public Task WriteAsync(ProfileSettingsState value, CancellationToken ct)
        {
            if (Fail) throw new IOException("Fixture");
            Saved = value;
            return Task.CompletedTask;
        }
        public Task<ProfileSettings> ReadImportAsync(string path, ProfileSettings defaults, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task ExportAsync(string path, ProfileSettings value, CancellationToken ct) => throw new NotSupportedException();
        public Task<RemoteProfileSettings> ReadSettingsAsync(int slot, CancellationToken ct) => throw new NotSupportedException();
        public Task PushSettingsAsync(int slot, RemoteProfileSettings basis, ProfileSettingsUpdate update, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
