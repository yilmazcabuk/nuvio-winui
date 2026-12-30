using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Nuvio.Application.Settings;
using Nuvio.Domain.Settings;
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
        caption.SetHeight(48);
        try
        {
            await ResizeWindow(1070);
            await CheckDialog(false, dismissOutside: true);
            Check(profile.Settings.Current == new ProfileSettings(), "Outside click abandons the Settings draft");
            await CheckCommitAsync();
            await CheckDialog(false);
            Check(profile.Settings.Current is { ColorTheme: ProfileTheme.Ocean, StartFullscreen: true },
                "Explicit Save keeps the edits from before the previews");
            await CheckDialog(true);
            Check(profile.Settings.Current == new ProfileSettings(), "Apply defaults explicitly resets the saved profile");
        }
        finally { caption.SetHeight(0); }

        async Task CheckCommitAsync()
        {
            var store = new PreferenceFixture();
            var settings = new ProfileSettingsService(store, store);
            foreach (var action in new[] { "Cancel", "Hide", "Discard", "Retry" })
            {
                var dialog = new SettingsDialog(settings, new WindowsSettingsPicker(window.AppWindow.Id),
                    "Fixture", Visibility.Visible, true, default, null, "Add-ons", "Sign out") { XamlRoot = host.XamlRoot };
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
                dialog.Rotate.IsOn = false;
                if (action == "Cancel") Invoke(close);
                if (action == "Hide") dialog.Hide();
                if (action == "Discard")
                {
                    Invoke(dialog.Session);
                    await Task.Delay(250);
                    Check(dialog.confirming && dialog.Destination == SettingsDestination.Account &&
                        close.FocusState != FocusState.Unfocused, "Sign out with edits offers Save or Discard and focuses Cancel");
                    Invoke(close);
                    await Task.Delay(250);
                    Check(!dialog.confirming && !dialog.Rotate.IsOn && dialog.Destination == SettingsDestination.None,
                        "Canceling sign out preserves the unsaved draft");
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
                        settings.HasPendingChanges && store.Saved is { Value.RotateFeatured: false },
                        "Save before sync writes the draft and keeps the sync request");
                else
                    Check(!settings.HasPendingChanges && store.Saved == null && settings.Current.RotateFeatured &&
                        (action != "Discard" || dialog.Destination == SettingsDestination.Sync),
                        $"{action} leaves stored preferences and pending sync unchanged");
            }
        }

        async Task CheckSourceActions(SettingsDialog dialog)
        {
            var draft = dialog.Draft();
            var close = (Button)DialogPresentation.Part(dialog, "CloseButton")!;
            dialog.Search(UiStrings.Current[LabelKey.AddonsConfigure]);
            Check(dialog.SourceActions.Visibility == Visibility.Visible && dialog.Provider.Visibility == Visibility.Visible,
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
                Check(dialog.SourcesSection.Visibility == Visibility.Visible &&
                    dialog.SourceActions.Visibility == Visibility.Visible &&
                    dialog.SourceActions.Children.OfType<Button>().Where(b => b.Visibility == Visibility.Visible).SequenceEqual(new[] { button }) &&
                    button.FocusState != FocusState.Unfocused, $"Localized Settings search isolates and focuses {destination}");
                Invoke(button);
                for (int i = 0; i < 80 && !dialog.confirming; i++) await Task.Delay(25);
                Check(dialog.confirming && dialog.Destination == destination,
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
            var dialog = new SettingsDialog(profile.Settings, new WindowsSettingsPicker(window.AppWindow.Id),
                "Fixture", Visibility.Collapsed, true, default, profile.Tracking, UiStrings.Current[LabelKey.AddonsConfigure], "Sign in")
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
                    dialog.ThemePicker.SelectedIndex = Array.IndexOf(Themes, ProfileTheme.Ocean);
                    dialog.Fullscreen.IsOn = true;
                    if (dismissOutside)
                    {
                        var card = DialogPresentation.Part(dialog, "BackgroundElement")!;
                        var backdrop = (Button)DialogPresentation.Part(dialog, "DialogBackdrop")!;
                        Check(card.TransformToVisual(dialog).TransformPoint(default).Y >= 48 &&
                            backdrop.ActualWidth > card.ActualWidth, "The entire Settings card clears the caption buttons");
                        Invoke(backdrop);
                        Check(await showing.WaitAsync(TimeSpan.FromSeconds(5)) == ContentDialogResult.None &&
                            dialog.DismissedOutside(), "Outside closes Settings without triggering a footer action");
                        return;
                    }
                    dialog.Search(dialog.SubtitleLabel.Text.ToUpperInvariant());
                    dialog.UpdateLayout();
                    Check(dialog.PlaybackCard.Visibility == Visibility.Visible &&
                        dialog.AppearanceCard.Visibility == Visibility.Collapsed && dialog.sectionLinks.Length == 1 &&
                        dialog.sectionLinks[0].Tag as string == nameof(PlaybackSection),
                        "Localized setting names filter both the form and its section links");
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
                    Check(dialog.WindowsOptions.Visibility == Visibility.Visible && dialog.DeviceActions.Visibility == Visibility.Visible,
                        "Windows is discoverable in profile settings");
                    dialog.Search("tray");
                    dialog.SubmitSearch();
                    await Task.Delay(250);
                    Check(dialog.windowsTarget == "Tray" && dialog.WindowsOptions.FocusState != FocusState.Unfocused,
                        "Searching tray focuses the Windows link and targets the notification area control");
                    dialog.Search(UiStrings.Current[LabelKey.SettingsAppearanceReduceMotion]);
                    Check(dialog.windowsTarget == "ReduceMotion", "Localized motion settings target Windows");
                    dialog.Search(UiStrings.Current[LabelKey.UpdatesChannelTitle]);
                    dialog.SubmitSearch();
                    await Task.Delay(250);
                    Check(dialog.updatesTarget == "Channel" && dialog.UpdateOptions.FocusState != FocusState.Unfocused,
                        "Localized update channel search focuses the Updates link");
                    await CheckSourceActions(dialog);
                    dialog.Search("no-such-setting-032");
                    Check(dialog.NoResults.Visibility == Visibility.Visible && dialog.sectionLinks.Length == 0 &&
                        dialog.ClearSearch.Visibility == Visibility.Visible,
                        "An unmatched setting leaves no phantom sections");
                    dialog.UpdateLayout();
                    DesignGallery.CheckHover(dialog.ClearSearch, "Clear settings search", Check);
                    Invoke(dialog.ClearSearch);
                    await Task.Delay(250);
                    Check(dialog.NoResults.Visibility == Visibility.Collapsed && dialog.sectionLinks.Length == 10 &&
                        dialog.Fullscreen.IsOn && dialog.ThemePicker.SelectedIndex == Array.IndexOf(Themes, ProfileTheme.Ocean),
                        "Clearing Settings search restores all sections and retains draft changes");
                    var scrollTargets = new List<UIElement>();
                    void TrackRequest(UIElement sender, BringIntoViewRequestedEventArgs args)
                    {
                        if (!args.Handled && (args.TargetElement == dialog.Fullscreen || args.TargetElement == dialog.PlaybackSection))
                            scrollTargets.Add(args.TargetElement);
                    }
                    dialog.Fields.BringIntoViewRequested += TrackRequest;
                    Invoke(dialog.sectionLinks.Single(link => Equals(link.Tag, nameof(PlaybackSection))));
                    // Focus moves before the animated scroll finishes. Searching midway saves a
                    // partial offset, which can still correspond to the preceding section.
                    bool PlaybackInView() => dialog.currentSection?.Tag as string == nameof(PlaybackSection) &&
                        Math.Abs(dialog.PlaybackSection.TransformToVisual(dialog.Preferences).TransformPoint(default).Y) <= 1;
                    for (int i = 0; i < 100 && !PlaybackInView(); i++) await Task.Delay(25);
                    dialog.Fields.BringIntoViewRequested -= TrackRequest;
                    Check(scrollTargets.Count == 1 && scrollTargets[0] == dialog.PlaybackSection,
                        "Only the heading scroll request reaches the viewport during a section jump");
                    Check(PlaybackInView() && ReferenceEquals(FocusManager.GetFocusedElement(host.XamlRoot), dialog.Fullscreen),
                        $"Playback jump reaches the section and focuses its first setting (offset {dialog.Preferences.VerticalOffset}, " +
                        $"header {dialog.PlaybackSection.TransformToVisual(dialog.Preferences).TransformPoint(default).Y}, " +
                        $"section {dialog.currentSection?.Tag}, focus {dialog.Fullscreen.FocusState})");
                    // Exercise the modal editor. Filtering while focus is still on Fullscreen makes
                    // WinUI scroll a different field into view as soon as Playback is hidden.
                    var search = caption.DialogSearch?.Field ?? throw new InvalidOperationException("Missing Settings search");
                    search.SetTarget(dialog);
                    var query = (TextBox)search.FindName("Query");
                    query.Focus(FocusState.Keyboard);
                    query.Text = "Windows";
                    var clear = (Button)DialogPresentation.Part(query, "DeleteButton")!;
                    for (int i = 0; i < 80 && (dialog.SearchText != "Windows" || clear.ActualWidth == 0 ||
                         dialog.Preferences.VerticalOffset > 1); i++) await Task.Delay(25);
                    Check(dialog.SearchText == "Windows" && clear.Visibility == Visibility.Visible &&
                        dialog.PlaybackSection.Visibility == Visibility.Collapsed, "Typing in Settings filters out Playback");
                    DesignGallery.CheckHover(clear, "Clear modal query", Check);
                    Invoke(clear);
                    for (int i = 0; i < 100 && (dialog.SearchText != "" || !PlaybackInView()); i++) await Task.Delay(25);
                    Check(query.Text == "" && dialog.SearchText == "" && PlaybackInView(),
                        $"Clearing a search returns to Playback (saved {dialog.unfilteredOffset}, " +
                        $"restored {dialog.Preferences.VerticalOffset}, section {dialog.currentSection?.Tag})");
                    dialog.ThemePicker.Focus(FocusState.Keyboard);
                    double ThemeTop() => dialog.ThemePicker.TransformToVisual(dialog.Preferences).TransformPoint(default).Y;
                    for (int i = 0; i < 80 && ThemeTop() < -1; i++) await Task.Delay(25);
                    Check(ThemeTop() >= -1 && ThemeTop() < dialog.Preferences.ActualHeight &&
                        dialog.ThemePicker.FocusState == FocusState.Keyboard, "Ordinary keyboard focus still scrolls settings into view");
                    caption.SetHeight(0);
                    await Task.Delay(200);
                    Check(Math.Abs(dialog.Pane.Height - (host.XamlRoot.Size.Height - 144)) < 1,
                        "The open settings form follows caption height changes");
                    caption.SetHeight(48);
                    Invoke(dialog.TrackingLink);
                    await Task.Delay(550);
                    await ResizeWindow(540);
                    DesignGallery.CheckHovers(dialog, "Compact settings", Check);
                    var top = dialog.TrackingSection.TransformToVisual(dialog.Preferences).TransformPoint(default).Y;
                    Check(dialog.SectionPicker.Visibility == Visibility.Visible &&
                          top >= -2 && top < dialog.Preferences.ActualHeight &&
                          dialog.currentSection == dialog.TrackingLink, "Narrowing Settings keeps Tracking visible");
                    // A later navigation can supersede the pick before the ComboBox callback runs.
                    dialog.SectionPicker.SelectedIndex = 0;
                    dialog.Jump(dialog.TrackingLink, focus: false);
                    await Task.Yield();
                    Check(dialog.currentSection == dialog.TrackingLink &&
                        dialog.SectionPicker.SelectedItem == dialog.TrackingLink.Content,
                        "A queued pick does not override a newer section selection");
                    dialog.SectionPicker.SelectedIndex = 0;
                    await Task.Delay(550);
                    Check(ReferenceEquals(FocusManager.GetFocusedElement(host.XamlRoot), dialog.ThemePicker),
                        "Compact section picker moves focus to the chosen section");
                    dialog.SectionPicker.SelectedItem = dialog.sectionLinks.Single(link => Equals(link.Tag, nameof(SourcesSection))).Content;
                    await Task.Delay(550);
                    Check(dialog.currentSection?.Tag as string == nameof(SourcesSection) &&
                        dialog.Provider.FocusState != FocusState.Unfocused && dialog.Plugins.Visibility == Visibility.Visible &&
                        dialog.Servers.Visibility == Visibility.Visible, "Compact Sources navigation shows all actions and focuses Add-ons");
                    dialog.Search("no-such-setting-032");
                    Check(dialog.SectionPicker.Visibility == Visibility.Collapsed && dialog.SettingsTitle.Visibility == Visibility.Visible,
                        "Compact search with no results replaces the empty section picker with the title");
                }
                dialog.Search((string)dialog.ResetButton.Content);
                dialog.Reset(dialog.ResetButton, new RoutedEventArgs());
                await Task.Delay(350);
                Check(dialog.SearchText.Length == 0 && dialog.sectionLinks.Length == 6 &&
                    dialog.SourceActions.Visibility == Visibility.Collapsed,
                    "Reset from filtered Settings clears the query and keeps unavailable actions hidden");
                Check(dialog.PrimaryButtonText == UiStrings.Current[LabelKey.SettingsApplyDefaults] &&
                    dialog.SaveHint.Text.Contains(dialog.AppearanceSection.Text) &&
                    dialog.SaveHint.Text.Contains(dialog.PlaybackSection.Text) &&
                    !dialog.SaveHint.Text.Contains(dialog.SearchSection.Text),
                    "Reset preview names only affected groups and requires Apply");
                if (!apply)
                {
                    dialog.Hide();
                    await Task.Delay(350);
                    Check(!showing.IsCompleted && !dialog.PreviewingChanges && dialog.Fullscreen.IsOn &&
                        dialog.sectionLinks.Length == 10 && profile.Settings.Current == new ProfileSettings(),
                        "Cancel reset restores the earlier draft without committing it");
                    var previous = dialog.Draft();
                    dialog.Preview(new ProfileSettings(), LabelKey.SettingsApplyImport, UiStrings.Current[LabelKey.SettingsReviewImport]);
                    await Task.Delay(250);
                    Invoke((Button)DialogPresentation.Part(dialog, "CloseButton")!);
                    await Task.Delay(350);
                    Check(!showing.IsCompleted && dialog.Draft() == previous && !dialog.PreviewingChanges &&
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

        static void Invoke(Button button) =>
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

        async Task ResizeWindow(int width)
        {
            window.AppWindow.ResizeClient(new SizeInt32((int)(width * scale), (int)(590 * scale)));
            await Task.Delay(450);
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
        public Task<ProfileSettingsState?> ReadAsync(CancellationToken ct) => Task.FromResult(Saved);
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
