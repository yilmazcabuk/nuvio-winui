using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;

namespace Nuvio.Desktop.Integration;

public sealed partial class UpdatesDialog
{
    private sealed class View(UpdatesPanel panel)
    {
        internal ComboBox Channel { get; } = (ComboBox)panel.FindName("Channel");
        internal ToggleSwitch Automatic { get; } = (ToggleSwitch)panel.FindName("Automatic");
        internal Button CheckButton { get; } = (Button)panel.FindName("CheckButton");
        internal TextBlock Status { get; } = (TextBlock)panel.FindName("Status");
        internal ProgressBar Transfer { get; } = (ProgressBar)panel.FindName("Transfer");
        internal StackPanel ReleasePanel { get; } = (StackPanel)panel.FindName("ReleasePanel");
        internal TextBlock ReleaseTitle { get; } = (TextBlock)panel.FindName("ReleaseTitle");
        internal Button SkipVersion { get; } = (Button)panel.FindName("SkipVersion");
        internal Button Download { get; } = (Button)panel.FindName("Download");
        internal Button Install { get; } = (Button)panel.FindName("Install");
    }

    internal static async Task CheckReleaseUiAsync(Window window, List<string> results)
    {
        Environment.SetEnvironmentVariable("NUVIO_TEST_PROFILE", Guid.NewGuid().ToString("N"));
        using var services = new DesktopServices();
        var profile = services.ForGuest(null);
        var model = new Home.HomeViewModel(profile.Library, profile.Catalog, profile.Saved, profile.Settings, profile.Sync,
            profile.NextUp, [], null, "Test", profile.Tracking, profile.Collections);
        var host = new Home.HomeView(model, window.AppWindow.Id)
        {
            FlowDirection = Strings.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Loaded += (_, _) => loaded.TrySetResult();
        window.Content = host;
        window.Activate();
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var feed = new SyntheticRelease();
        var service = new UpdateCenter(new UpdateService(feed, "0.1.44-beta"), feed, "0.1.44-beta");

        service.Changed += () => host.ShowUpdateNotice(service.Notice, service.ShowBanner);
        host.NoticeDismissed += service.DismissBanner;
        using (var dialog = new UpdatesDialog(service, true) { XamlRoot = host.XamlRoot })
        {
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Opened += (_, _) => opened.TrySetResult();
            var view = new View(dialog.panel);
            var showing = dialog.ShowAsync().AsTask();
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
            try
            {
                AssertUi((dialog.FlowDirection == FlowDirection.RightToLeft) == Strings.IsRightToLeft &&
                    view.CheckButton.Content as string == Strings[LabelKey.ComposeSettingsRootCheckUpdatesTitle],
                    "Update labels follow " + Strings.Locale + " direction");
                var resources = Microsoft.UI.Xaml.Application.Current.Resources;
                AssertUi(dialog.Title is TextBlock heading && Math.Abs(heading.FontSize - (double)resources["UtilityTitleSize"]) < .01 &&
                    dialog.CornerRadius == (CornerRadius)resources["PanelCorner"] && view.Status.Visibility == Visibility.Collapsed &&
                    dialog.PrimaryButtonStyle == (Style)resources["DialogPrimaryAction"] &&
                    dialog.CloseButtonStyle == (Style)resources["DialogAction"],
                    "Dialog uses the desktop display scale, matched actions and no empty status row");
                AssertUi(new ToggleSwitchAutomationPeer(view.Automatic).GetName() == Strings[LabelKey.WindowsCheckUpdatesAtLaunch] &&
                    new ButtonAutomationPeer(view.CheckButton).GetName() == Strings[LabelKey.ComposeSettingsRootCheckUpdatesTitle] &&
                    new ProgressBarAutomationPeer(view.Transfer).GetName() == Strings[LabelKey.UpdatesTitleStatus],
                    "Update controls expose localized names to automation");
                var failures = Enum.GetValues<UpdateFailure>().Select(UpdateMessages.Failure).ToArray();
                AssertUi(failures.All(text => !string.IsNullOrWhiteSpace(text)) &&
                    failures.Distinct().Count() == failures.Length, "Every error category has its own message");
                AssertUi(!service.Preferences.CheckAtLaunch && feed.Requests == 0, "Manual check is the default");
                feed.DenyWrite = true;
                view.Channel.SelectedIndex = (int)UpdateChannel.Stable;
                AssertUi(view.Channel.SelectedIndex == (int)UpdateChannel.AllReleases &&
                    view.Status.Text == Strings[LabelKey.WindowsUpdatePreferencesFailed] &&
                    view.Status.Visibility == Visibility.Visible && feed.Requests == 0,
                    "Denied write restores the saved channel and displays the error");
                feed.DenyWrite = false;
                feed.CheckFailure = true;
                await Invoke(view.CheckButton);
                AssertUi(view.Status.Text == Strings[LabelKey.WindowsUpdateFeedFailed] && view.CheckButton.IsEnabled &&
                    view.Channel.IsEnabled && dialog.Release == null, "Feed errors allow a fresh manual check");
                feed.CheckFailure = false;
                await Invoke(view.CheckButton);
                AssertUi(service.Notice != null && view.ReleasePanel.Visibility == Visibility.Visible &&
                    view.ReleaseTitle.Text.Contains("0.1.45-beta"), "Matching Windows update appears");
                AssertUi(host.HasReleaseIndicator("0.1.45-beta"), "Profile menu, badge and accessible status show the release");
                AssertUi((string)view.SkipVersion.Content == Strings[LabelKey.UpdatesSkipVersion],
                    "Skipping identifies the scope of the dismissal");
                await Invoke(view.SkipVersion);
                AssertUi(host.HasReleaseIndicator(null) && view.Status.Visibility == Visibility.Collapsed,
                    "Dismissal clears the badge and accessible status");
                AssertUi(service.Notice == null && service.Preferences.IgnoredTag == "v0.1.45-beta",
                    "Dismissal hides this tag");
                var restarted = new UpdateCenter(new UpdateService(feed, "0.1.44-beta"),
                    feed, "0.1.44-beta");
                restarted.Save(restarted.Preferences with { CheckAtLaunch = true });
                await restarted.CheckAsync(false, default);
                AssertUi(restarted.Notice == null, "Launch check respects the skipped version");
                await restarted.CheckAsync(true, default);
                AssertUi(restarted.Notice?.Tag == "v0.1.45-beta", "Manual check can recover a skipped version");
                view.Channel.SelectedIndex = 0;
                await Invoke(view.CheckButton);
                AssertUi(service.Preferences.Channel == UpdateChannel.Stable && service.Notice == null &&
                    view.Status.Text == Strings[LabelKey.UpdatesWaitingForStable], "Stable excludes beta");
                view.Channel.SelectedIndex = 2;
                await Invoke(view.CheckButton);
                feed.RejectChecksum = true;
                await Invoke(view.Download);
                AssertUi(view.Status.Text == Strings[LabelKey.WindowsChecksumFailed] &&
                    dialog.Package == null && view.Download.IsEnabled && string.IsNullOrEmpty(dialog.PrimaryButtonText),
                    "Failed verification leaves no Install action and allows a retry");
                feed.RejectChecksum = false;
                await Invoke(view.Download);
                AssertUi(view.Status.Text.EndsWith(Strings[LabelKey.WindowsInstallerClosesApp], StringComparison.Ordinal),
                    "Confirmation explains the Windows Installer handoff");
                AssertUi(dialog.Package != null && dialog.PrimaryButtonText == Strings[LabelKey.ActionInstall] &&
                    !feed.Retained, "Download needs separate confirmation");
            }
            finally
            {
                dialog.Hide();
                await showing;
            }
        }
        AssertUi(feed.Discarded && !feed.Retained, "Closing discards the verified download");
        AssertUi(host.NoticeWithinBounds(), "Update banner reserves its own row above Home");
        foreach (var button in new[] { host.InfoButton, host.UpdateButton, host.DismissButton })
            DesignGallery.CheckHover(button, $"Update banner {button.Name}", AssertUi);
        bool? request = null;
        host.UpdatesRequested += download => request = download;
        await Invoke(host.InfoButton);
        AssertUi(request == false, "Notes request opens the dialog without downloading");
        await Invoke(host.UpdateButton);
        AssertUi(request == true, "The banner's Update action requests a download");
        feed.Discarded = false;
        using (var direct = new UpdatesDialog(service, true, downloadOnOpen: true) { XamlRoot = host.XamlRoot })
        {
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            direct.Opened += (_, _) => opened.TrySetResult();
            var displaying = direct.ShowAsync().AsTask();
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
            try
            {
                AssertUi(direct.Package != null && direct.PrimaryButtonText == Strings[LabelKey.ActionInstall] &&
                    !feed.Retained, "Banner action stages the download without installing");
                DesignGallery.CheckHovers(direct, "Update confirmation", AssertUi);
            }
            finally
            {
                direct.Hide();
                await displaying;
            }
        }
        AssertUi(new ButtonAutomationPeer(host.DismissButton).GetName() == Strings[LabelKey.UpdatesDismissForSession],
            "The banner close action announces its temporary scope");
        await Invoke(host.DismissButton);
        AssertUi(host.HasReleaseIndicator("0.1.45-beta", showBanner: false) && feed.Discarded &&
            service.Preferences.IgnoredTag == null, "Close hides the banner but keeps the update in the profile menu");
        await CheckInline();
        model.Cancel();

        async Task CheckInline()
        {
            var preferences = new SyntheticRelease();
            var updates = new UpdateCenter(new UpdateService(preferences, "0.1.44-beta"), preferences, "0.1.44-beta");
            await updates.CheckAsync(true, default);
            var original = updates.Notice;
            using var editor = new UpdatesPanel(updates, true, inline: true);
            var view = new View(editor);
            var changed = 0;
            var installs = 0;
            editor.DraftChanged += () => changed++;
            editor.InstallRequested += () => installs++;
            var holder = new ContentDialog
            {
                XamlRoot = host.XamlRoot, Content = new ScrollViewer { Content = editor },
                CloseButtonText = Strings[LabelKey.ActionCancel]
            };
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            holder.Opened += (_, _) => opened.TrySetResult();
            var showing = holder.ShowAsync().AsTask();
            try
            {
                await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                view.Channel.SelectedIndex = (int)UpdateChannel.Stable;
                await Invoke(view.CheckButton);
                AssertUi(editor.HasChanges && changed > 0 && editor.Release == null &&
                    updates.Notice == original && preferences.Load().Channel == UpdateChannel.AllReleases,
                    "Checking a draft channel leaves the saved channel and its notice alone");
                view.Channel.SelectedIndex = (int)UpdateChannel.AllReleases;
                AssertUi(!editor.HasChanges && editor.Release == original, "Returning to the saved channel restores the offer");
                view.Automatic.IsOn = true;
                AssertUi(editor.HasChanges && !preferences.Load().CheckAtLaunch, "Launch checks change only in the settings draft");
                await Invoke(view.SkipVersion);
                AssertUi(editor.HasChanges && editor.Release == null && updates.Notice == original &&
                    preferences.Load().IgnoredTag == null, "Inline Skip remains pending until Save");
                preferences.DenyWrite = true;
                AssertUi(!editor.SaveDraft() && editor.HasChanges && updates.Notice == original, "A failed write keeps the update draft for retry");
                preferences.DenyWrite = false;
                AssertUi(editor.SaveDraft() && !editor.HasChanges && updates.Notice == null &&
                    preferences.Load().CheckAtLaunch && preferences.Load().IgnoredTag == original!.Tag,
                    "Save applies the launch check and update dismissal");
                view.Channel.SelectedIndex = (int)UpdateChannel.Beta;
                await Invoke(view.CheckButton);
                await Invoke(view.Download);
                AssertUi(editor.Package != null && installs == 0 && view.Install.Visibility == Visibility.Visible &&
                    preferences.Load().Channel == UpdateChannel.AllReleases, "A verified inline download waits for Install without saving settings");
                await Invoke(view.Install);
                AssertUi(installs == 1 && !preferences.Retained, "Only the explicit inline Install action requests the verified package");
            }
            finally
            {
                holder.Hide();
                await showing;
            }
        }

        static async Task Invoke(Button button)
        {
            var peer = new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(100);
        }
        void AssertUi(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            results.Add(message);
        }
    }

    private sealed class SyntheticRelease : IUpdateFeed, IUpdatePreferences, IUpdatePackage
    {
        public string Path => throw new InvalidOperationException();
        public bool Retained, Discarded, DenyWrite, CheckFailure, RejectChecksum;
        public int Requests;
        private UpdatePreferences saved = new();
        public UpdatePreferences Load() => saved;
        public void Save(UpdatePreferences preferences)
        {
            if (DenyWrite) throw new UnauthorizedAccessException();
            saved = preferences;
        }
        public void Dispose() => Discarded = true;
        public void RetainForInstaller() => Retained = true;
        public Task<IReadOnlyList<UpdateRelease>> ReleasesAsync(CancellationToken ct)
        {
            Requests++;
            if (CheckFailure) throw new UpdateException(UpdateFailure.Feed, "internal feed diagnostic");
            return Task.FromResult<IReadOnlyList<UpdateRelease>>(new UpdateRelease[]
            {
                new("v0.1.45-beta", null, "Update notes", false, true, new ReleaseAsset[] {
                    new("Nuvio-Windows-x64-0.1.45-beta.msi", 2000000), new("SHA256SUMS.txt", 90) })
            });
        }

        public Task<IUpdatePackage> DownloadVerifiedAsync(DesktopUpdate update, IProgress<double>? progress,
            CancellationToken ct) => RejectChecksum
                ? Task.FromException<IUpdatePackage>(new UpdateException(UpdateFailure.Checksum, "internal checksum diagnostic"))
                : Task.FromResult<IUpdatePackage>(this);
    }
}
