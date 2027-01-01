using Microsoft.UI.Windowing;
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
    private DiscordPresence? presence;
    private Task sharing = Task.CompletedTask;
    private int generation;
    private bool profileActive;

    private void InitializeWindows()
    {
        sampling.Tick += (_, _) => UpdatePlayback();
        AppWindow.Changed += PlaybackWindowChanged;
        ApplyWindowPreferences(preferences.Load());
    }

    private void PlaybackWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (profileActive && (args.DidVisibilityChange || args.DidPresenterChange || args.DidSizeChange)
            && browser?.CurrentPage is PlayerView player)
            UpdateDisplayWake(PlaybackActivity.From(player.ShellSession, player.ShellSnapshot));
    }

    private void UpdateDisplayWake(PlaybackActivity state)
    {
        if (sandbox) return;
        if (!state.Playing) { wake.Update(state); return; }
        wake.Update(state, AppWindow.IsVisible,
            minimized: AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized });
    }

    private void AttachProfile(ProfileBrowser active, string directory)
    {
        profileActive = true;
        active.PageChanged += UpdatePlayback;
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
            }), () => new(preferences.Load(directory).Icon, icon =>
            {
                if (active != browser || lifetime.IsCancellationRequested) return;
                // Keep device changes made through the Windows subdialog while Settings was open.
                var choices = preferences.Load(directory) with { Icon = icon };
                preferences.Save(directory, choices);
                ApplyWindowPreferences(choices);
            }, sandbox ? null : icon => ShortcutIcons.Apply(new(Icon: icon))));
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
        else if (profileActive && browser?.CurrentPage is PlayerView player && player.ShellSnapshot is
            { IsReady: true, IsEnded: false, Error: null })
        {
            if (command == TrayAction.Toggle) player.TrayPlayPause();
            else if (command is TrayAction.Back or TrayAction.Forward) player.TrayJump(command == TrayAction.Back ? -10 : 10);
            UpdatePlayback();
        }
    }

    private void UpdatePlayback()
    {
        var player = profileActive ? browser?.CurrentPage as PlayerView : null;
        if (player == null) sampling.Stop();
        else if (!sampling.IsEnabled) sampling.Start();
        var state = player != null ? PlaybackActivity.From(player.ShellSession, player.ShellSnapshot)
            : profileActive && browser?.CurrentPage is DetailsView { Entry.File: null } details
                ? PlaybackActivity.Browsing(details.Entry.Title.Name)
                : PlaybackActivity.Idle;
        UpdateDisplayWake(state);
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
        AppWindow.Changed -= PlaybackWindowChanged;
        tray?.Dispose();
        tray = null;
        var stopped = DetachProfileAsync();
        wake.Dispose();
        return stopped;
    }
}
