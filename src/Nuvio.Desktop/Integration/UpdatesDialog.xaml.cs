using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Nuvio.Application.Localization;
using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;

namespace Nuvio.Desktop.Integration;

public sealed partial class UpdatesDialog : ContentDialog, IDisposable
{
    private readonly UpdateCenter center;
    private readonly bool allowInstall;
    private readonly CancellationTokenSource closing = new();
    private readonly CancellationToken token;
    private static UiStrings Strings => UiStrings.Current;
    private bool busy;
    internal IVerifiedUpdate? Package { get; private set; }
    internal DesktopUpdate? Release { get; private set; }

    internal UpdatesDialog(UpdateCenter center, bool allowInstall, bool downloadOnOpen = false)
    {
        this.center = center;
        this.allowInstall = allowInstall;
        token = closing.Token;
        InitializeComponent();
        Home.ProfileDialogLayout.Apply(this, Editor);
        Installed.Text = $"Nuvio {center.Version} · Windows x64";
        Channel.SelectedIndex = (int)center.Preferences.Channel;
        Automatic.IsChecked = center.Preferences.CheckAtLaunch;
        Channel.SelectionChanged += (_, _) =>
        {
            if (Channel.SelectedIndex != (int)center.Preferences.Channel) Save();
        };
        Automatic.Click += (_, _) => Save();
        Closing += (_, _) => closing.Cancel();
        Display(center.Notice);
        if (downloadOnOpen) Opened += (_, _) => BeginDownload();
    }

    private bool Save(string? skipped = null)
    {
        try
        {
            var value = center.Preferences.Select((UpdateChannel)Channel.SelectedIndex);
            center.Save(value with
            {
                CheckAtLaunch = Automatic.IsChecked == true,
                IgnoredTag = skipped ?? value.IgnoredTag
            });
            Display(center.Notice);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A failed write must not leave the UI promising an opt-in or a channel change.
            Channel.SelectedIndex = (int)center.Preferences.Channel;
            Automatic.IsChecked = center.Preferences.CheckAtLaunch;
            SetStatus(Strings[LabelKey.WindowsUpdatePreferencesFailed]);
            return false;
        }
    }

    private void SetStatus(string message)
    {
        if (token.IsCancellationRequested || Status.Text == message) return;
        Status.Text = message;
        Status.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (message.Length > 0 && Status.IsLoaded && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            FrameworkElementAutomationPeer.CreatePeerForElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Display(DesktopUpdate? release)
    {
        Release = release;
        ReleasePanel.Visibility = release == null ? Visibility.Collapsed : Visibility.Visible;
        SetStatus(release == null ? "" : Strings[allowInstall ? LabelKey.UpdatesTitleAvailable : LabelKey.UpdatesNotAvailable]);
        if (release == null) return;
        ReleaseTitle.Text = $"Nuvio {release.Version} · {release.SizeBytes / 1048576d:N1} MiB";
        Notes.Text = string.IsNullOrWhiteSpace(release.Notes) ? Strings[LabelKey.UpdatesNoReleaseNotes] : release.Notes;
        Download.IsEnabled = allowInstall;
    }

    private void Dismiss(object sender, RoutedEventArgs args)
    {
        if (!busy && Release != null) Save(Release.Tag);
    }

    private async void Check(object sender, RoutedEventArgs args)
    {
        if (busy || !Save()) return;
        Display(null);
        SetBusy(true);
        SetStatus(Strings[LabelKey.ServerConnectChecking]);
        try
        {
            if (await center.CheckAsync(true, token) is not { } check || token.IsCancellationRequested) return;
            Display(check.Available);
            if (check.Available == null)
                SetStatus(Strings[check.WaitingForStable ? LabelKey.UpdatesWaitingForStable : LabelKey.UpdatesMessageNoUpdates]);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (UpdateException e)
        {
            SetStatus(UpdateMessages.Failure(e.Reason));
        }
        finally { if (!token.IsCancellationRequested) SetBusy(false); }
    }

    private void DownloadUpdate(object sender, RoutedEventArgs args) => BeginDownload();

    private async void BeginDownload()
    {
        if (busy || Release == null || !allowInstall || Package != null) return;
        SetBusy(true);
        Transfer.IsIndeterminate = false;
        Transfer.Value = 0;
        SetStatus(Strings[LabelKey.UpdatesMessageDownloading]);
        try
        {
            var progress = new Progress<double>(value =>
            {
                if (busy && !token.IsCancellationRequested) Transfer.Value = value;
            });
            var package = await center.DownloadAsync(Release, progress, token);
            if (token.IsCancellationRequested) { package.Dispose(); return; }
            Package = package;
            SetStatus(Strings[LabelKey.UpdatesMessageReady] + " " + Strings[LabelKey.WindowsInstallerClosesApp]);
            Transfer.Visibility = ReleasePanel.Visibility = Visibility.Collapsed;
            PrimaryButtonText = Strings[LabelKey.ActionInstall];
            Status.StartBringIntoView();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (UpdateException e)
        {
            SetStatus(UpdateMessages.Failure(e.Reason));
        }
        finally { if (!token.IsCancellationRequested && Package == null) SetBusy(false); }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Automatic.IsEnabled = Channel.IsEnabled = CheckButton.IsEnabled = SkipVersion.IsEnabled = !value;
        Download.IsEnabled = allowInstall && !value;
        Transfer.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        Transfer.IsIndeterminate = value;
        CloseButtonText = Strings[value ? LabelKey.ActionCancel : LabelKey.ActionDone];
    }

    public void Dispose()
    {
        closing.Cancel();
        Package?.Dispose();
        closing.Dispose();
    }
}
