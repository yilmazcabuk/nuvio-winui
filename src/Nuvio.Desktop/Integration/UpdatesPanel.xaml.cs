using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Nuvio.Application.Localization;
using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;

namespace Nuvio.Desktop.Integration;

public sealed partial class UpdatesPanel : UserControl, IDisposable
{
    private readonly UpdateCenter center;
    private readonly bool allowInstall;
    private readonly bool inline;
    private readonly CancellationTokenSource closing = new();
    private readonly CancellationToken token;
    private static UiStrings Strings => UiStrings.Current;
    private UpdateCenter checks;
    private UpdatePreferences draft;
    private bool dismissed;
    internal bool IsBusy { get; private set; }
    internal bool HasChanges => dismissed || draft != center.Preferences;
    internal event Action? DraftChanged;
    internal event Action? InstallRequested;
    internal event Action? ActionsChanged;
    internal IVerifiedUpdate? Package { get; private set; }
    internal DesktopUpdate? Release { get; private set; }

    internal UpdatesPanel(UpdateCenter center, bool allowInstall, bool inline = false)
    {
        this.center = checks = center;
        this.allowInstall = allowInstall;
        this.inline = inline;
        draft = center.Preferences;
        token = closing.Token;
        InitializeComponent();
        if (inline)
        {
            Body.Padding = Preferences.Padding = ReleasePanel.Padding = new Thickness(0);
            Preferences.Background = ReleasePanel.Background = null;
            Preferences.CornerRadius = ReleasePanel.CornerRadius = new CornerRadius(0);
            Body.Spacing = Preferences.Spacing = ReleasePanel.Spacing = 10;
        }
        Installed.Text = $"Nuvio {center.Version} · Windows x64";
        Channel.SelectedIndex = (int)draft.Channel;
        Automatic.IsOn = draft.CheckAtLaunch;
        Channel.SelectionChanged += (_, _) =>
        {
            if (Channel.SelectedIndex < 0 || Channel.SelectedIndex == (int)draft.Channel) return;
            var channel = (UpdateChannel)Channel.SelectedIndex;
            checks = inline && channel != center.Preferences.Channel ? center.Preview(channel) : center;
            dismissed = false;
            draft = center.Preferences.Select(channel) with { CheckAtLaunch = draft.CheckAtLaunch };
            Display(inline ? checks.Notice : null);
            Changed();
        };
        Automatic.Toggled += LaunchCheckChanged;
        Display(center.Notice);
    }

    private void ArrangePreferences(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width - Preferences.Padding.Left - Preferences.Padding.Right;
        var stack = width < 440 * DesktopMotion.SystemSettings.TextScaleFactor;
        void Place(Control action)
        {
            Grid.SetColumn(action, stack ? 0 : 1);
            Grid.SetRow(action, stack ? 1 : 0);
            Grid.SetColumnSpan(action, stack ? 2 : 1);
            action.Margin = stack ? new Thickness(0, 8, 0, 0) : new Thickness(12, 0, 0, 0);
            action.MaxWidth = stack ? double.PositiveInfinity : width * .52;
        }
        Place(CheckButton);
        Place(Channel);
        Channel.MinWidth = stack ? 0 : 200;
        CheckButton.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    }

    private void LaunchCheckChanged(object sender, RoutedEventArgs args)
    {
        var value = Automatic.IsOn;
        if (value == draft.CheckAtLaunch) return;
        draft = draft with { CheckAtLaunch = value };
        Changed();
    }

    private void Changed()
    {
        if (inline) DraftChanged?.Invoke();
        else SaveDraft();
    }

    internal bool SaveDraft()
    {
        if (!HasChanges) return true;
        try
        {
            center.Save(draft);
            dismissed = false;
            if (!inline) Display(center.Notice);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Settings keeps the unsaved draft for Retry. The standalone dialog writes immediately.
            if (!inline)
            {
                dismissed = false;
                draft = center.Preferences;
                Channel.SelectedIndex = (int)draft.Channel;
                Automatic.IsOn = draft.CheckAtLaunch;
                Display(center.Notice);
            }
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
        if (IsBusy || Release == null) return;
        draft = draft with { IgnoredTag = Release.Tag };
        dismissed = true;
        Display(null);
        Changed();
    }

    private async void Check(object sender, RoutedEventArgs args)
    {
        if (IsBusy || token.IsCancellationRequested) return;
        Display(null);
        SetBusy(true);
        SetStatus(Strings[LabelKey.ServerConnectChecking]);
        try
        {
            if (await checks.CheckAsync(true, token) is not { } check || token.IsCancellationRequested) return;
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

    internal async void BeginDownload()
    {
        if (IsBusy || token.IsCancellationRequested || Release == null || !allowInstall || Package != null) return;
        SetBusy(true);
        Transfer.IsIndeterminate = false;
        Transfer.Value = 0;
        SetStatus(Strings[LabelKey.UpdatesMessageDownloading]);
        try
        {
            var progress = new Progress<double>(value =>
            {
                if (IsBusy && !token.IsCancellationRequested) Transfer.Value = value;
            });
            var package = await checks.DownloadAsync(Release, progress, token);
            if (token.IsCancellationRequested) { package.Dispose(); return; }
            Package = package;
            SetStatus(Strings[LabelKey.UpdatesMessageReady] + " " + Strings[LabelKey.WindowsInstallerClosesApp]);
            Transfer.Visibility = ReleasePanel.Visibility = Visibility.Collapsed;
            if (inline) Install.Visibility = Visibility.Visible;
            ActionsChanged?.Invoke();
            if (inline) Install.StartBringIntoView();
            else Status.StartBringIntoView();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (UpdateException e)
        {
            SetStatus(UpdateMessages.Failure(e.Reason));
        }
        finally { if (!token.IsCancellationRequested && Package == null) SetBusy(false); }
    }

    private void InstallUpdate(object sender, RoutedEventArgs args)
    {
        if (inline && Package != null && !token.IsCancellationRequested) InstallRequested?.Invoke();
    }

    private void SetBusy(bool value)
    {
        IsBusy = value;
        Automatic.IsEnabled = Channel.IsEnabled = CheckButton.IsEnabled = SkipVersion.IsEnabled = !value;
        Download.IsEnabled = allowInstall && !value;
        Transfer.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        Transfer.IsIndeterminate = value;
        ActionsChanged?.Invoke();
    }

    internal void Cancel() => closing.Cancel();

    public void Dispose()
    {
        Cancel();
        Package?.Dispose();
        closing.Dispose();
    }
}
