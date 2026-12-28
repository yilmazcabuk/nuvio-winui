using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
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
        var host = new Grid();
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
            await CheckDialog(false);
            Check(profile.Settings.Current is { ColorTheme: ProfileTheme.Ocean, StartFullscreen: true },
                "Cancel reset keeps the edits from before the preview");
            await CheckDialog(true);
            Check(profile.Settings.Current == new ProfileSettings(), "Apply defaults explicitly resets the saved profile");
        }
        finally { caption.SetHeight(0); }

        async Task CheckDialog(bool apply, bool dismissOutside = false)
        {
            var dialog = new SettingsDialog(profile.Settings, new WindowsSettingsPicker(window.AppWindow.Id),
                "Fixture", Visibility.Collapsed, true, default, profile.Tracking)
            {
                XamlRoot = host.XamlRoot, IsGuest = true, PrimaryButtonText = "Add-ons", SecondaryButtonText = "Sign in"
            };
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
                    dialog.Search("no-such-setting-032");
                    Check(dialog.NoResults.Visibility == Visibility.Visible && dialog.sectionLinks.Length == 0,
                        "An unmatched setting leaves no phantom sections");
                    dialog.Search("");
                    Check(dialog.NoResults.Visibility == Visibility.Collapsed && dialog.sectionLinks.Length == 8 &&
                        dialog.Fullscreen.IsOn && dialog.ThemePicker.SelectedIndex == Array.IndexOf(Themes, ProfileTheme.Ocean),
                        "Clearing Settings search restores all sections and retains draft changes");
                    Invoke(dialog.sectionLinks.Single(link => Equals(link.Tag, nameof(PlaybackSection))));
                    await Task.Delay(550);
                    Check(ReferenceEquals(FocusManager.GetFocusedElement(host.XamlRoot), dialog.Fullscreen),
                        "Playback jump focuses its first setting");
                    caption.SetHeight(0);
                    await Task.Delay(200);
                    Check(Math.Abs(dialog.Pane.Height - (host.XamlRoot.Size.Height - 144)) < 1,
                        "The open settings form follows caption height changes");
                    caption.SetHeight(48);
                    Invoke(dialog.TrackingLink);
                    await Task.Delay(550);
                    await ResizeWindow(540);
                    var top = dialog.TrackingSection.TransformToVisual(dialog.Preferences).TransformPoint(default).Y;
                    Check(dialog.SectionPicker.Visibility == Visibility.Visible &&
                          top >= -2 && top < dialog.Preferences.ActualHeight &&
                          dialog.currentSection == dialog.TrackingLink, "Narrowing Settings keeps Tracking visible");
                    dialog.SectionPicker.SelectedIndex = 0;
                    await Task.Delay(550);
                    Check(ReferenceEquals(FocusManager.GetFocusedElement(host.XamlRoot), dialog.ThemePicker),
                        "Compact section picker moves focus to the chosen section");
                    dialog.Search("no-such-setting-032");
                    Check(dialog.SectionPicker.Visibility == Visibility.Collapsed && dialog.SettingsTitle.Visibility == Visibility.Visible,
                        "Compact search with no results replaces the empty section picker with the title");
                }
                dialog.Search((string)dialog.ResetButton.Content);
                dialog.Reset(dialog.ResetButton, new RoutedEventArgs());
                await Task.Delay(350);
                Check(dialog.SearchText.Length == 0 && dialog.sectionLinks.Length == 6,
                    "Reset from filtered Settings clears the query and keeps unavailable actions hidden");
                Check(dialog.PrimaryButtonText == UiStrings.Current[LabelKey.SettingsApplyDefaults] &&
                    dialog.SaveHint.Text.Contains(dialog.AppearanceSection.Text) &&
                    dialog.SaveHint.Text.Contains(dialog.PlaybackSection.Text) &&
                    !dialog.SaveHint.Text.Contains(dialog.SearchSection.Text),
                    "Reset preview names only affected groups and requires Apply");
                if (apply) Invoke((Button)DialogPresentation.Part(dialog, "PrimaryButton")!);
                else dialog.Hide();
                await showing.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                if (!showing.IsCompleted) dialog.Hide();
                await showing;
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
}
