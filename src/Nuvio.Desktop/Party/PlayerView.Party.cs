using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Application.Player;
using Nuvio.Application.Player.Controls;
using Nuvio.Desktop.Party;
using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;

namespace Nuvio.Desktop.Player;

// The panel owns the heartbeat, including while collapsed or between player instances.
internal sealed record SuspendedParty(PartySession Session, PartyPanel Panel);

public sealed partial class PlayerView
{
    private PartySession? party;
    private PartyPanel? partyPanel;
    private Button? partyReturnTo;
    private bool PartyOpen => PartyDock.Visibility == Visibility.Visible;
    private bool offeredNext;
    private bool syncing;
    private PlaybackDelayKind displayedWait;
    internal PartySession? CurrentParty => party;
    private bool CanPlayNext => _canPlayNext && PendingPartyPreview == null &&
        (party?.Snapshot == null || party is { Connected: true, NeedsEpisodeSource: false, Snapshot.IsHost: true });
    internal PartyPreview? PendingPartyPreview { get; private set; }
    internal Func<PartyMedia, string?>? PreviewArtwork { get; set; }
    internal Func<PartyMedia, CancellationToken, Task<string?>>? PreviewArtworkAsync { get; set; }

    internal void EnableParty(PartyService service, PlaybackSession session, SuspendedParty? suspended = null)
    {
        if (suspended != null && suspended.Session.TryResumePlayer(session, _player))
        {
            party = suspended.Session;
            AttachPartyPanel(suspended.Panel);
        }
        else
        {
            suspended?.Panel.Detach();
            if (PartyMedia.From(session) == null) return;
            party = service.Open(session, _player);
        }
        UpdatePartyStatus();
    }

    private void AttachPartyPanel(PartyPanel panel)
    {
        partyPanel = panel;
        panel.PreviewArtwork = PreviewArtwork;
        panel.PreviewArtworkAsync = PreviewArtworkAsync;
        panel.MicrophoneChanged += ShowMicrophone;
        panel.StatusChanged += UpdatePartyStatus;
        AttachReactions(panel);
        panel.SetVisible(false);
        PartyContent.Child = panel;
    }

    internal void JoinPartyWhenReady(PartyPreview preview)
    {
        if (_detached || party == null || party.Snapshot != null || PendingPartyPreview != null) return;
        PendingPartyPreview = preview;
        UpdateSeekControls(false);
        Sample += JoinOnReady;
        ArrangePartyBar();
    }

    private async void JoinOnReady(PlaybackSnapshot state)
    {
        if (state.IsEnded || _detached || party == null || PendingPartyPreview is not { } invitation) return;
        Sample -= JoinOnReady;
        if (!state.IsPaused) _player.SetPaused(true);
        if (partyPanel == null) AttachPartyPanel(new PartyPanel(party));
        var panel = partyPanel!;
        bool joined = await panel.JoinInvitationAsync(invitation);
        // A failed source can already have handed the pending invitation to its replacement.
        if (_detached || Failed || partyPanel != panel) return;
        PendingPartyPreview = null;
        UpdateSeekControls(_player.Snapshot.CanSeek);
        UpdatePartyStatus();
        Reveal();
        if (!joined)
        {
            CloseMenu();
            ShowParty(WatchParty, new());
        }
    }

    private void ShowParty(object sender, RoutedEventArgs args)
    {
        if (_detached || Failed || party == null || PendingPartyPreview != null) return;
        if (_compact) RestorePresenter();
        CancelHold();
        Reveal();
        if (partyPanel == null) AttachPartyPanel(new PartyPanel(party));
        partyReturnTo = sender is Button { FocusState: FocusState.Keyboard } button ? button : null;
        PartyDock.Visibility = Visibility.Visible;
        ArrangePartyDock();
        partyPanel!.SetVisible(true);
        UpdatePartyStatus();
        ClosePartyDock.Focus(partyReturnTo == null ? FocusState.Programmatic : FocusState.Keyboard);
        if (ReferenceEquals(sender, PartyChat)) partyPanel.OpenChat();
        if (ReferenceEquals(sender, PartyVoice)) partyPanel.OpenVoice();
    }

    private void DismissParty(object sender, RoutedEventArgs args) => HidePartyDock();

    private void HidePartyDock(bool restoreFocus = true)
    {
        if (!PartyOpen) return;
        partyPanel?.CancelConfirmation();
        partyPanel?.SetVisible(false);
        PartyDock.Visibility = PartyShade.Visibility = Visibility.Collapsed;
        if (restoreFocus && !_detached && !Failed)
        {
            Reveal();
            ArrangePartyBar();
            if (partyReturnTo != null) UpdateLayout();
            if (partyReturnTo?.Focus(FocusState.Keyboard) != true) Focus(FocusState.Programmatic);
        }
        partyReturnTo = null;
    }

    private void FitPartyDock(object sender, SizeChangedEventArgs args) => ArrangePartyDock();

    private void ArrangePartyDock()
    {
        if (!PartyOpen) return;
        // Preserve a usable video and transport area. Only the smallest windows need a light-dismiss pane.
        bool side = ActualWidth >= 820 || ActualWidth >= 720 && ActualHeight < 560;
        bool below = !side && ActualHeight >= 560;
        bool overlay = !side && !below;
        Grid.SetColumn(PartyDock, side ? 1 : 0);
        Grid.SetRow(PartyDock, below ? 1 : 0);
        PartyDock.Width = below ? double.NaN : Math.Min(ActualWidth, Math.Clamp(ActualWidth * .32, 348, 420));
        PartyDock.Height = below ? Math.Clamp(ActualHeight * .5, 280, 460) : double.NaN;
        PartyDock.HorizontalAlignment = overlay ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        PartyDock.BorderThickness = below ? new(0, 1, 0, 0) : new(1, 0, 0, 0);
        PartyDock.TabFocusNavigation = overlay ? KeyboardNavigationMode.Cycle : KeyboardNavigationMode.Local;
        Show(PartyShade, overlay);
        if (overlay && !PartyHasFocus()) ClosePartyDock.Focus(FocusState.Programmatic);
    }

    private bool PartyHasFocus()
    {
        if (!PartyOpen || XamlRoot == null) return false;
        for (var node = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject; node != null;
             node = VisualTreeHelper.GetParent(node))
            if (node == PartyDock) return true;
        return false;
    }

    private void UpdatePartyStatus()
    {
        syncing = party?.Synchronizing == true;
        displayedWait = _wait.Kind;
        Next.IsEnabled = CanPlayNext;
        UpdateSeekControls(_player.Snapshot.CanSeek);
        var reason = TransportAllowed ? "" : UiStrings.Current[PendingPartyPreview != null ? LabelKey.PartyJoining :
            party?.Connected == false ? LabelKey.PartyReconnecting : LabelKey.PartyHostOnlyNote];
        if (AutomationProperties.GetHelpText(PlayPause) != reason)
        {
            AutomationProperties.SetHelpText(PlayPause, reason);
            if (!TransportAllowed) CancelHold();
        }
        if (party?.Snapshot is { } room)
        {
            var labels = UiStrings.Current;
            PartyCount.Text = room.Members.Length.ToString();
            bool buffering = displayedWait == PlaybackDelayKind.Buffering || room.Members.Any(member =>
                member.Id != room.MemberId && party.Readiness(member.Id) == PartyReadiness.Buffering);
            PartyStatusIcon.Glyph = !party.Connected || syncing ? "\uE895" : buffering ? "\uE916" : "\uE716";
            PartyConnection.Text = labels[!party.Connected ? LabelKey.PartyReconnecting :
                syncing ? LabelKey.PartySyncingPlayback :
                buffering ? LabelKey.PartyBuffering :
                room.Party?.Playback?.Waiting == true ? party.AllReady ? LabelKey.PartyAllReady : LabelKey.PartyWaiting :
                room.Party?.Playback?.Paused == true ? LabelKey.PartyPaused : LabelKey.PartyReady];
            DockPlaybackStatus.Text = PartyConnection.Text;
            Describe(PartyStatus, $"{labels[LabelKey.PartyTitle]} · {labels[LabelKey.PartyPeople]} {PartyCount.Text} · {PartyConnection.Text}");
            int unread = partyPanel?.UnreadCount ?? 0;
            Show(UnreadBadge, unread > 0);
            UnreadCount.Text = unread > 99 ? "99+" : unread.ToString();
            Describe(PartyChat, unread > 0 ? $"{labels[LabelKey.PartyChatNewMessages]} {unread}" : labels[LabelKey.PartyTabChat]);
            bool muted = party.Voice is { Connected: true, Muted: true };
            bool deafened = party.Voice is { Connected: true, Deafened: true };
            PartyVoiceIcon.Glyph = deafened ? "\uE74F" : muted ? "\uEC54" : "\uE720";
            var voice = labels[LabelKey.WindowsVoice];
            if (muted) voice += $" · {labels[deafened ? LabelKey.PartyDeafened : LabelKey.ComposePlayerMuted]}";
            Describe(PartyVoice, voice);
        }
        Show(DockPlaybackStatus, party?.Snapshot != null);
        ArrangePartyBar();

        static void Describe(Button button, string label)
        {
            if (AutomationProperties.GetName(button) == label) return;
            AutomationProperties.SetName(button, label);
            ToolTipService.SetToolTip(button, label);
        }
    }

    private void ArrangePartyBar()
    {
        double width = PlayerStage.ActualWidth;
        var layout = PlayerLayout.For(width, PlayerStage.ActualHeight);
        bool available = !_compact && !PartyOpen && PendingPartyPreview == null && party != null;
        bool inRoom = available && party?.Snapshot != null;
        bool visible = Chrome.IsHitTestVisible;
        bool identity = !layout.Short && !_compact && !inRoom && LiveMic.Visibility != Visibility.Visible;
        Show(Identity, identity);
        Show(MediaTitle, identity);
        Show(EpisodeCode, identity && !string.IsNullOrEmpty(EpisodeCode.Text));
        bool labeled = width >= 660 && !layout.Short;
        Show(WatchLabel, labeled);
        WatchParty.Width = labeled ? double.NaN : layout.Button;
        WatchParty.Padding = labeled ? new Thickness(14, 0, 14, 0) : new Thickness(0);
        Show(WatchParty, available && !inRoom && width >= 300);
        bool showChat = inRoom && (visible || partyPanel?.UnreadCount > 0);
        Show(PartyStatus, showChat || inRoom && party?.Connected == false);
        Show(PartyChat, showChat);
        Show(PartyVoice, inRoom && visible && party?.VoiceAvailable == true && LiveMic.Visibility != Visibility.Visible);
        if (!inRoom && LiveMic.Visibility != Visibility.Visible) return;

        double back = visible && ClosePlayer.Visibility == Visibility.Visible ? layout.Button + 8 : 0;
        PartyBar.Margin = new(layout.Side + back, layout.Inset, 0, 0);
        foreach (Button button in PartyBar.Children)
        {
            button.Height = layout.Button;
            button.CornerRadius = new(layout.Button / 2d);
        }
        Show(LiveMicLabel, true);
        Show(PartyConnection, true);
        var size = new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity);
        Header.Measure(size);
        // PartyBar's measured margin already reserves the back button and leading inset.
        double space = width - layout.Side - (visible ? Header.DesiredSize.Width : 0) - 6;
        // Measure translated labels and scaled type before dropping shortcuts. Live mute always wins.
        foreach (var optional in new UIElement[] { PartyConnection, LiveMicLabel, PartyVoice, PartyChat, PartyStatus })
        {
            PartyBar.Measure(size);
            if (PartyBar.DesiredSize.Width <= space) break;
            Show(optional, false);
        }
        if (inRoom && visible && PartyStatus.Visibility != Visibility.Visible && width >= 300)
            Show(WatchParty, true);
    }

    private void ShowMicrophone(bool active)
    {
        if (LiveMic.Visibility == VisibleWhen(active)) return;
        Show(LiveMic, active);
        ArrangePartyBar();
    }

    private void MutePartyMic(object sender, RoutedEventArgs args) => partyPanel?.MuteMic();

    // A guest can finish early. Keep the current room alive until the host changes episode,
    // leaves, or the viewer chooses Back. A host chooses the next source on their own device.
    private bool StayForNextEpisode()
    {
        if (party?.Snapshot?.Party?.Media.MetaType != "series") return false;
        if (party.NeedsEpisodeSource || !party.Snapshot.IsHost || !party.Connected) return true;
        if (!_canPlayNext) return false;
        if (!offeredNext && !MenuOpen && !_locked && !PartyHasFocus())
        {
            offeredNext = true;
            OpenStreams(Next, true);
        }
        return true;
    }

    internal void NotifyPartyFailure(string message)
    {
        if (_detached) return;
        Reveal();
        ShowMessage(message);
        _hideMessageAt = Environment.TickCount64 + 4000;
    }

    private bool TryPartyControl(bool? paused = null, long? position = null)
    {
        if (PendingPartyPreview != null) return true;
        if (party?.Snapshot == null || partyPanel == null) return false;
        if (!TransportAllowed) ShowMessage(UiStrings.Current[party.Connected ? LabelKey.PartyHostOnlyNote : LabelKey.PartyReconnecting]);
        else partyPanel.ChangePlayback(paused, position);
        return true;
    }

    private void SuspendParty()
    {
        if (party?.Snapshot == null || partyPanel == null)
        {
            CloseParty();
            return;
        }
        HidePartyDock(false);
        party.SuspendPlayer();
        partyPanel.PlayerSuspended();
    }

    internal SuspendedParty? TakeParty()
    {
        if (party?.Snapshot == null || partyPanel == null) return null;
        SuspendParty();
        var suspended = new SuspendedParty(party, partyPanel);
        ReleasePartyPanel();
        return suspended;
    }

    private void ReleasePartyPanel()
    {
        Sample -= JoinOnReady;
        if (partyPanel != null)
        {
            partyPanel.MicrophoneChanged -= ShowMicrophone;
            partyPanel.StatusChanged -= UpdatePartyStatus;
            DetachReactions(partyPanel);
            PartyContent.Child = null;
            partyPanel = null;
        }
        party = null;
        Show(LiveMic, false);
        ArrangePartyBar();
    }

    private void CloseParty()
    {
        HidePartyDock(false);
        if (partyPanel != null) partyPanel.Detach();
        else if (party != null) _ = party.DisposeAsync();
        ReleasePartyPanel();
    }
}
