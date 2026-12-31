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

        service.Changed += () => host.ShowUpdateNotice(service.Notice);
        using (var dialog = new UpdatesDialog(service, true) { XamlRoot = host.XamlRoot })
        {
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Opened += (_, _) => opened.TrySetResult();
            var showing = dialog.ShowAsync().AsTask();
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
            try
            {
                AssertUi((dialog.FlowDirection == FlowDirection.RightToLeft) == Strings.IsRightToLeft &&
                    dialog.CheckButton.Content as string == Strings[LabelKey.ComposeSettingsRootCheckUpdatesTitle],
                    "Update labels follow " + Strings.Locale + " direction");
                var resources = Microsoft.UI.Xaml.Application.Current.Resources;
                AssertUi(dialog.Title is TextBlock heading && Math.Abs(heading.FontSize - (double)resources["UtilityTitleSize"]) < .01 &&
                    dialog.CornerRadius == (CornerRadius)resources["PanelCorner"] && dialog.Status.Visibility == Visibility.Collapsed &&
                    dialog.PrimaryButtonStyle == (Style)resources["DialogPrimaryAction"] &&
                    dialog.CloseButtonStyle == (Style)resources["DialogAction"],
                    "Dialog uses the desktop display scale, matched actions and no empty status row");
                AssertUi(new CheckBoxAutomationPeer(dialog.Automatic).GetName() == Strings[LabelKey.WindowsCheckUpdatesAtLaunch] &&
                    new ButtonAutomationPeer(dialog.CheckButton).GetName() == Strings[LabelKey.ComposeSettingsRootCheckUpdatesTitle] &&
                    new ProgressBarAutomationPeer(dialog.Transfer).GetName() == Strings[LabelKey.UpdatesTitleStatus],
                    "Update controls expose localized names to automation");
                var failures = Enum.GetValues<UpdateFailure>().Select(UpdateMessages.Failure).ToArray();
                AssertUi(failures.All(text => !string.IsNullOrWhiteSpace(text)) &&
                    failures.Distinct().Count() == failures.Length, "Every error category has its own message");
                AssertUi(!service.Preferences.CheckAtLaunch && feed.Requests == 0, "Manual check is the default");
                feed.DenyWrite = true;
                dialog.Channel.SelectedIndex = (int)UpdateChannel.Stable;
                AssertUi(dialog.Channel.SelectedIndex == (int)UpdateChannel.AllReleases &&
                    dialog.Status.Text == Strings[LabelKey.WindowsUpdatePreferencesFailed] &&
                    dialog.Status.Visibility == Visibility.Visible && feed.Requests == 0,
                    "Denied write restores the saved channel and displays the error");
                feed.DenyWrite = false;
                feed.CheckFailure = true;
                await Invoke(dialog.CheckButton);
                AssertUi(dialog.Status.Text == Strings[LabelKey.WindowsUpdateFeedFailed] && dialog.CheckButton.IsEnabled &&
                    dialog.Channel.IsEnabled && dialog.Release == null, "Feed errors allow a fresh manual check");
                feed.CheckFailure = false;
                await Invoke(dialog.CheckButton);
                AssertUi(service.Notice != null && dialog.ReleasePanel.Visibility == Visibility.Visible &&
                    dialog.ReleaseTitle.Text.Contains("0.1.45-beta"), "Matching Windows update appears");
                AssertUi(host.HasReleaseIndicator("0.1.45-beta"), "Profile menu, badge and accessible status show the release");
                AssertUi((string)dialog.SkipVersion.Content == Strings[LabelKey.UpdatesSkipVersion],
                    "Skipping identifies the scope of the dismissal");
                await Invoke(dialog.SkipVersion);
                AssertUi(host.HasReleaseIndicator(null) && dialog.Status.Visibility == Visibility.Collapsed,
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
                dialog.Channel.SelectedIndex = 0;
                await Invoke(dialog.CheckButton);
                AssertUi(service.Preferences.Channel == UpdateChannel.Stable && service.Notice == null &&
                    dialog.Status.Text == Strings[LabelKey.UpdatesWaitingForStable], "Stable excludes beta");
                dialog.Channel.SelectedIndex = 2;
                await Invoke(dialog.CheckButton);
                feed.RejectChecksum = true;
                await Invoke(dialog.Download);
                AssertUi(dialog.Status.Text == Strings[LabelKey.WindowsChecksumFailed] &&
                    dialog.Package == null && dialog.Download.IsEnabled && string.IsNullOrEmpty(dialog.PrimaryButtonText),
                    "Failed verification leaves no Install action and allows a retry");
                feed.RejectChecksum = false;
                await Invoke(dialog.Download);
                AssertUi(dialog.Status.Text.EndsWith(Strings[LabelKey.WindowsInstallerClosesApp], StringComparison.Ordinal),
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
        var dismissed = false;
        host.NoticeDismissed += () => dismissed = true;
        await Invoke(host.DismissButton);
        AssertUi(dismissed && feed.Discarded, "Close dismisses the notice after cancelling install");
        model.Cancel();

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
