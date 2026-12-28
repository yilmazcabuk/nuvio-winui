using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Details;
using Nuvio.Desktop.Home;
using Nuvio.Desktop.Player;
using Nuvio.Windows.Integration;

namespace Nuvio.Desktop;

public sealed partial class MainWindow
{
    private readonly WindowsPreferencesStore preferences;
    private readonly LocalDiagnostics diagnostics;
    private readonly bool sandbox;
    private readonly DispatcherTimer sampling = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DisplayWake wake = new();
    private ITrayIcon? tray;
    private long overlayChanged;
    private DiscordPresence? presence;
    private Task sharing = Task.CompletedTask;
    private int generation;
    private bool profileActive;

    private void InitializeWindows()
    {
        sampling.Tick += (_, _) => UpdatePlayback();
        overlayChanged = Overlay.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (_, _) => UpdatePlayback());
        ApplyWindowPreferences(preferences.Load());
    }

    private void AttachProfile(ProfileBrowser active, string directory)
    {
        profileActive = true;
        active.RegisterUpdates(services.Updates, !sandbox, (release, package) => InstallUpdateAsync(active, release, package));
        CheckAtLaunch();
        active.RegisterWindowsDialog(() => new Integration.WindowsDialog(preferences.Load(directory), diagnostics, sandbox, services.DiscordDefault,
            choices =>
            {
                if (active != browser || lifetime.IsCancellationRequested)
                    return UiStrings.Current[LabelKey.WindowsProfileClosed];
                preferences.Save(directory, choices);
                ChangeSharing(choices.DiscordApplicationId);
                ApplyWindowPreferences(choices);
                return choices.CloseToTray && tray?.Installed != true
                    ? UiStrings.Current[LabelKey.WindowsTrayUnavailable] : null;
            }));
        ChangeSharing(preferences.Load(directory).DiscordApplicationId);
    }

    private void ApplyWindowPreferences(WindowsPreferences choices)
    {
        DesktopMotion.Reduced = choices.ReduceMotion;
        var icon = choices.IconPath(AppContext.BaseDirectory);
        AppWindow.SetIcon(icon);
        tray?.Dispose();
        tray = null;
        if (choices.CloseToTray && !sandbox)
            tray = new TrayIcon(WinRT.Interop.WindowNative.GetWindowHandle(this), icon,
                command => DispatcherQueue.TryEnqueue(() => HandleTray(command)));
        UpdatePlayback();
    }

    private void HandleTray(TrayAction command)
    {
        if (lifetime.IsCancellationRequested) return;
        if (command == TrayAction.Open) ActivateLinks([]);
        else if (command == TrayAction.Quit) Shutdown();
        else if (profileActive && Overlay.Content is PlayerView player && player.ShellSnapshot is
            { IsReady: true, IsEnded: false, Error: null })
        {
            if (command == TrayAction.Toggle) player.TrayPlayPause();
            else if (command is TrayAction.Back or TrayAction.Forward) player.TrayJump(command == TrayAction.Back ? -10 : 10);
            UpdatePlayback();
        }
    }

    private void UpdatePlayback()
    {
        var player = profileActive ? Overlay.Content as PlayerView : null;
        if (player == null) sampling.Stop();
        else if (!sampling.IsEnabled) sampling.Start();
        var state = player != null ? PlaybackActivity.From(player.ShellSession, player.ShellSnapshot)
            : profileActive && Overlay.Content is DetailsView { Entry.File: null } details
                ? PlaybackActivity.Browsing(details.Entry.Title.Name)
                : PlaybackActivity.Idle;
        if (!sandbox) wake.Update(state);
        tray?.Update(state);
        presence?.Update(state);
    }

    private void ChangeSharing(string? applicationId)
    {
        var previous = presence;
        presence = null;
        sharing = ReplaceAsync(sharing, ++generation);
        async Task ReplaceAsync(Task prior, int expected)
        {
            await prior;
            if (previous != null) await previous.DisposeAsync();
            if (sandbox || applicationId == null || expected != generation || !profileActive) return;
            presence = new DiscordPresence(applicationId, TimeProvider.System);
            UpdatePlayback();
        }
    }

    private Task DetachProfileAsync()
    {
        profileActive = false;
        ChangeSharing(null);
        UpdatePlayback();
        return sharing;
    }

    private Task StopWindowsAsync()
    {
        Overlay.UnregisterPropertyChangedCallback(ContentControl.ContentProperty, overlayChanged);
        tray?.Dispose();
        tray = null;
        var stopped = DetachProfileAsync();
        wake.Dispose();
        return stopped;
    }
}
