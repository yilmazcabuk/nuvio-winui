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
        var host = new Grid();
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Loaded += (_, _) => loaded.TrySetResult();
        window.Content = host;
        window.Activate();
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var feed = new SyntheticRelease();
        var service = new UpdateCenter(new UpdateService(feed, "0.1.44-beta"), feed, "0.1.44-beta");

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
                AssertUi(!service.Preferences.CheckAtLaunch && feed.Requests == 0, "Manual check is the default");
                feed.DenyWrite = true;
                dialog.Channel.SelectedIndex = (int)UpdateChannel.Stable;
                AssertUi(dialog.Channel.SelectedIndex == (int)UpdateChannel.AllReleases &&
                    dialog.Status.Text.Length > 0 && feed.Requests == 0, "Denied write restores the saved channel");
                feed.DenyWrite = false;
                await Invoke(dialog.CheckButton);
                AssertUi(service.Notice != null && dialog.ReleasePanel.Visibility == Visibility.Visible &&
                    dialog.ReleaseTitle.Text.Contains("0.1.45-beta"), "Matching Windows update appears");
                await Invoke(dialog.Later);
                AssertUi(service.Notice == null && service.Preferences.IgnoredTag == "v0.1.45-beta",
                    "Dismissal hides this tag");
                dialog.Channel.SelectedIndex = 0;
                await Invoke(dialog.CheckButton);
                AssertUi(service.Preferences.Channel == UpdateChannel.Stable && service.Notice == null &&
                    dialog.Status.Text == Strings[LabelKey.UpdatesWaitingForStable], "Stable excludes beta");
                dialog.Channel.SelectedIndex = 2;
                await Invoke(dialog.CheckButton);
                await Invoke(dialog.Download);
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
        public bool Retained, Discarded, DenyWrite;
        public int Requests;
        public UpdatePreferences Load() => new();
        public void Save(UpdatePreferences preferences)
        {
            if (DenyWrite) throw new UnauthorizedAccessException();
        }
        public void Dispose() => Discarded = true;
        public void RetainForInstaller() => Retained = true;
        public Task<IReadOnlyList<UpdateRelease>> ReleasesAsync(CancellationToken ct)
        {
            Requests++;
            return Task.FromResult<IReadOnlyList<UpdateRelease>>(new UpdateRelease[]
            {
                new("v0.1.45-beta", null, null, false, true, new ReleaseAsset[] {
                    new("Nuvio-Windows-x64-0.1.45-beta.msi", 2000000), new("SHA256SUMS.txt", 90) })
            });
        }

        public Task<IUpdatePackage> DownloadVerifiedAsync(DesktopUpdate update, IProgress<double>? progress,
            CancellationToken ct) => Task.FromResult<IUpdatePackage>(this);
    }
}
