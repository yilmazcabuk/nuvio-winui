using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Accounts;
using Nuvio.Application.Localization;
using Nuvio.Domain.Playback;

namespace Nuvio.Desktop.Home;

/// <summary>Profile-scoped feedback stays above page transitions and the fading player controls.</summary>
internal sealed class ProfileNotices
{
    private readonly List<PlaybackSession> unsaved = [];
    internal InfoBar Playback { get; } = new() { Severity = InfoBarSeverity.Warning };
    internal InfoBar Sync { get; } = new();
    internal StackPanel View { get; }
    internal Button Retry { get; } = new() { Content = UiStrings.Current[LabelKey.ActionRetry] };
    private readonly DispatcherTimer confirmation = new() { Interval = TimeSpan.FromSeconds(5) };
    private ProfileResources pendingFailures;
    internal bool Syncing { get; private set; }

    public ProfileNotices(Action retry)
    {
        confirmation.Tick += (_, _) => CancelSync();
        Retry.Click += (_, _) => retry();
        AutomationProperties.SetAutomationId(Retry, "RetrySync");
        AutomationProperties.SetAutomationId(Playback, "PlaybackSaveStatus");
        AutomationProperties.SetAutomationId(Sync, "ProfileSyncStatus");
        AutomationProperties.SetLiveSetting(Playback, AutomationLiveSetting.Assertive);
        AutomationProperties.SetLiveSetting(Sync, AutomationLiveSetting.Polite);
        View = new StackPanel { Spacing = 4, Children = { Playback, Sync } };
    }

    public void ReportPlayback(PlaybackSession session, bool saved)
    {
        var index = unsaved.FindIndex(session.IsSameItem);
        if (saved)
        {
            if (index < 0) return;
            unsaved.RemoveAt(index);
            if (unsaved.Count == 0) { Playback.IsOpen = false; return; }
            if (!Playback.IsOpen) return;
        }
        else
        {
            // A timer retries the same checkpoint every 15 seconds.
            if (index >= 0) return;
            unsaved.Add(session);
        }
        Playback.Title = unsaved[^1].Title;
        Show(Playback, LabelKey.WindowsPlaybackSaveError);
    }

    public void CancelSync()
    {
        confirmation.Stop();
        Syncing = false;
        Sync.IsOpen = false;
    }

    public void BeginSync()
    {
        confirmation.Stop();
        Syncing = true;
        Sync.Severity = InfoBarSeverity.Informational;
        Sync.IsClosable = false;
        Sync.ActionButton = null;
        Show(Sync, LabelKey.WindowsSyncing);
    }

    public void EndSync(ProfileResources failed, bool manual)
    {
        if (!manual && (Syncing || (failed == ProfileResources.None && confirmation.IsEnabled))) return;
        var newFailures = failed & ~pendingFailures;
        pendingFailures = failed;
        confirmation.Stop();
        Syncing = false;
        Sync.IsClosable = true;
        if (failed != ProfileResources.None)
        {
            if (!manual && newFailures == ProfileResources.None) return;
            Sync.Severity = InfoBarSeverity.Warning;
            Sync.ActionButton = Retry;
            Show(Sync, LabelKey.WindowsSyncPaused);
        }
        else
        {
            Sync.ActionButton = null;
            Sync.Severity = InfoBarSeverity.Success;
            if (manual)
            {
                Show(Sync, LabelKey.WindowsSynced);
                confirmation.Start();
            }
            else Sync.IsOpen = false;
        }
    }

    private static void Show(InfoBar bar, LabelKey key)
    {
        var update = bar.IsOpen;
        bar.Message = UiStrings.Current[key];
        AutomationProperties.SetName(bar, $"{bar.Title} {bar.Message}".Trim());
        bar.IsOpen = true;
        if (update && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            FrameworkElementAutomationPeer.CreatePeerForElement(bar)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
