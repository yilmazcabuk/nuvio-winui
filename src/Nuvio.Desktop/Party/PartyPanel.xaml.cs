using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Domain.Party;

namespace Nuvio.Desktop.Party;

public sealed partial class PartyPanel : UserControl
{
    private readonly PartySession session;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private PartyMember[] guests = [];
    private Func<Task>? confirm;
    private Guid? pendingGuest;
    private long nextRefresh;
    private VoiceMember[]? displayedVoiceMembers;
    private bool detached;
    private bool busy;
    private bool refreshing;
    internal event Action<bool>? MicrophoneChanged;

    public PartyPanel(PartyService party) : this(party.Open()) { }

    internal PartyPanel(PartySession session)
    {
        this.session = session;
        InitializeComponent();
        Heading.Visibility = VisibleWhen(session.IsCompanion);
        var strings = UiStrings.Current;
        Intro.Text = (session.IsCompanion
            ? strings[LabelKey.PartyJoinDescription] + " " + strings[LabelKey.PartyHostHint]
            : strings[LabelKey.PartyStartDescription]) + " " + strings[LabelKey.WindowsWhoSeesParty];
        CreateRoom.Visibility = VisibleWhen(!session.IsCompanion);
        timer.Tick += Tick;
        session.RealtimeChanged += RealtimeChanged;
    }

    private static Visibility VisibleWhen(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public void Detach()
    {
        if (detached) return;
        detached = true;
        timer.Stop();
        timer.Tick -= Tick;
        session.RealtimeChanged -= RealtimeChanged;
        _ = session.DisposeAsync();
    }

    private void RealtimeChanged(string? notice)
    {
        if (detached) return;
        if (notice != null) Notify(notice);
        Render();
    }

    private async void Tick(object? sender, object args)
    {
        if (detached) return;
        session.Follow();
        session.MaintainRealtime();
        if (displayedVoiceMembers != (session.Voice is { Connected: true } voice ? voice.Members : null))
            RenderVoice();
        if (busy || refreshing || Environment.TickCount64 < nextRefresh && !session.RefreshRequested) return;
        refreshing = true;
        try
        {
            await session.RefreshAsync();
            nextRefresh = Environment.TickCount64 + (session.RealtimeConnected ? 8000 : 1500);
        }
        catch (OperationCanceledException) { }
        catch (PartyException error)
        {
            nextRefresh = Environment.TickCount64 + 4000;
            if (error.Closed || session.Connected) Notify(error.Message);
        }
        finally
        {
            refreshing = false;
            if (!detached) Render();
        }
    }

    private void StartParty(object sender, RoutedEventArgs args) => Run(session.CreateAsync);
    internal void PlayerSuspended() => RenderVoice();
    private void StopMic(object sender, RoutedEventArgs args) => MuteMic();
    private void StartVoice(object sender, RoutedEventArgs args) => Run(session.JoinVoiceAsync);
    private void LeaveVoice(object sender, RoutedEventArgs args)
    {
        session.StopVoice();
        RenderVoice();
    }

    private void ToggleMic(object sender, RoutedEventArgs args)
    {
        if (session.Voice is { Connected: true, Deafened: false } voice)
            Run(() => voice.SetStateAsync(!voice.Muted, false));
    }

    internal void MuteMic()
    {
        if (session.Voice is { Connected: true, Muted: false } voice)
        {
            if (busy || confirm != null)
            {
                session.StopVoice();
                RenderVoice();
            }
            else Run(() => voice.SetStateAsync(true, false));
        }
    }

    private void ToggleSound(object sender, RoutedEventArgs args)
    {
        if (session.Voice is { Connected: true } voice)
            Run(() => voice.SetStateAsync(true, !voice.Deafened));
    }

    private void RenderVoice()
    {
        VoiceControls.Visibility = VisibleWhen(session.VoiceAvailable && session.Connected);
        var voice = session.Voice;
        var joined = voice is { Connected: true };
        displayedVoiceMembers = joined ? voice!.Members : null;
        LiveMute.Visibility = VisibleWhen(joined && !voice!.Muted);
        MicrophoneChanged?.Invoke(joined && !voice!.Muted);
        JoinVoice.Visibility = VisibleWhen(!joined);
        VoiceActions.Visibility = VisibleWhen(joined);
        if (voice is not { Connected: true })
        {
            VoiceInfo.Text = UiStrings.Current[voice == null ? LabelKey.WindowsVoiceHint : LabelKey.WindowsVoiceOffline];
            return;
        }
        Mic.Visibility = VisibleWhen(voice.Muted && !voice.Deafened);
        Mic.Content = UiStrings.Current[LabelKey.WindowsUnmuteMic];
        Deafen.Content = UiStrings.Current[voice.Deafened ? LabelKey.WindowsListen : LabelKey.WindowsSilence];
        VoiceInfo.Text = string.Join(" · ", voice.Members.Select(m => m.DisplayName +
            (m.Deafened ? " (🔇)" : m.Muted ? $" ({UiStrings.Current[LabelKey.ComposePlayerMuted]})" : "")));
    }
    private void Join(object sender, RoutedEventArgs args) => Run(() => session.JoinAsync(Code.Text));
    private void Permissions(object sender, RoutedEventArgs args) => Run(() => session.SetHostOnlyAsync(HostOnly.IsChecked == true));
    private void TogglePlayback(object sender, RoutedEventArgs args) => ChangePlayback(session.Snapshot?.Party?.Playback?.Paused != true, null);
    private void Rewind(object sender, RoutedEventArgs args) => Skip(-10000);
    private void Forward(object sender, RoutedEventArgs args) => Skip(10000);
    private void Skip(long delta) => ChangePlayback(null, (session.Snapshot?.Party?.Playback?.Position(session.RoomTime) ?? 0) + delta);

    internal void ChangePlayback(bool? paused, long? position) => Run(() => session.PlaybackAsync(paused, position));

    private void Send(object sender, RoutedEventArgs args)
    {
        var text = Message.Text;
        Run(async () =>
        {
            await session.SendAsync(text);
            if (Message.Text == text) Message.Text = "";
        });
    }

    private void Leave(object sender, RoutedEventArgs args) => Run(() => LeaveRoomAsync(false));
    private void End(object sender, RoutedEventArgs args) => Ask(UiStrings.Current[LabelKey.PartyEndTitle], () => LeaveRoomAsync(true));

    private Task LeaveRoomAsync(bool end)
    {
        var leaving = session.LeaveAsync(end);
        RenderVoice();
        return leaving;
    }

    private void Remove(object sender, RoutedEventArgs args)
    {
        if (Guests.SelectedIndex < 0 || Guests.SelectedIndex >= guests.Length) return;
        var guest = guests[Guests.SelectedIndex];
        Ask(UiStrings.Current.Format(LabelKey.PartyRemoveTitle, guest.DisplayName), () => session.RemoveAsync(guest.Id), guest.Id);
    }

    private void Ask(string prompt, Func<Task> action, Guid? guest = null)
    {
        pendingGuest = guest;
        confirm = action;
        ProceedButton.Content = UiStrings.Current[guest.HasValue ? LabelKey.ActionRemove : LabelKey.PartyEnd];
        Controls.IsEnabled = false;
        Confirm.Visibility = Visibility.Visible;
        Prompt.Text = prompt;
        CancelButton.Focus(FocusState.Keyboard);
        Confirm.StartBringIntoView();
        FormFeedback.Announce(Prompt);
    }

    private void Proceed(object sender, RoutedEventArgs args)
    {
        var action = confirm;
        CancelConfirmation();
        if (action != null) Run(action);
    }

    private void Cancel(object sender, RoutedEventArgs args) => CancelConfirmation();

    internal void CancelConfirmation()
    {
        if (confirm == null) return;
        confirm = null;
        var previous = pendingGuest.HasValue ? RemoveMember : EndRoom;
        pendingGuest = null;
        Confirm.Visibility = Visibility.Collapsed;
        Controls.IsEnabled = !busy;
        if (IsLoaded && previous.IsEnabled && previous.Visibility == Visibility.Visible)
            previous.Focus(FocusState.Keyboard);
    }

    private async void Run(Func<Task> action)
    {
        if (detached || busy || confirm != null) return;
        busy = true;
        Controls.IsEnabled = false;
        Notify("");
        try { await action(); }
        catch (PartyException error) { Notify(error.Message); }
        catch (OperationCanceledException) { }
        finally
        {
            busy = false;
            if (!detached)
            {
                Controls.IsEnabled = true;
                Render();
            }
        }
    }

    private void Notify(string text)
    {
        Notice.Text = text;
        Notice.Visibility = VisibleWhen(text.Length > 0);
    }

    private void Render()
    {
        RenderVoice();
        var state = session.Snapshot;
        if (state?.Party is not { } room)
        {
            timer.Stop();
            nextRefresh = 0;
            CancelConfirmation();
            Active.Visibility = Visibility.Collapsed;
            Entry.Visibility = Visibility.Visible;
            guests = [];
            Guests.ItemsSource = null;
            Unread.Visibility = Visibility.Collapsed;
            Message.Text = Chat.Text = "";
            return;
        }
        if (!timer.IsEnabled) timer.Start();
        Active.Visibility = Visibility.Visible;
        Entry.Visibility = Visibility.Collapsed;
        Code.Text = "";
        RoomCode.Text = room.Code.Insert(3, " ");
        RoomTitle.Text = room.Media.Title;
        Members.Text = string.Join("\n", state.Members.Select(m => MemberLabel(m, m.Id == room.HostMemberId)));
        ChatStatus.Visibility = VisibleWhen(session.ChatUnavailable);
        Access.Text = UiStrings.Current[!session.Connected ? LabelKey.PartyReconnecting :
            room.HostOnly ? LabelKey.PartyHostOnlyNote : LabelKey.PartyControlEveryone];
        Transport.Visibility = VisibleWhen(session.CanControl);
        Pause.Content = UiStrings.Current[room.Playback?.Paused == true ? LabelKey.ActionPlay : LabelKey.ComposeActionPause];
        HostControls.Visibility = EndRoom.Visibility = VisibleWhen(session.Connected && state.IsHost);
        HostOnly.IsChecked = room.HostOnly;
        UpdateGuests(state.Members.Where(m => m.Id != state.MemberId).ToArray());
        if (!session.Connected || !state.IsHost) CancelConfirmation();
        UpdateChat(string.Join("\n", session.Chat.Select(m => $"{(m.Mine ? UiStrings.Current[LabelKey.PartyYou] : m.Name)} · {m.Body}")));
    }

    private string MemberLabel(PartyMember member, bool host)
    {
        var name = member.DisplayName + (host ? $" ({UiStrings.Current[LabelKey.PartyHost]})" : "");
        LabelKey? status = session.Readiness(member.Id) switch
        {
            PartyReadiness.Ready => LabelKey.PartyReady,
            PartyReadiness.Buffering => LabelKey.PartyBuffering,
            PartyReadiness.Companion => LabelKey.PartyCompanion,
            _ => null
        };
        return status == null ? name : $"{name} · {UiStrings.Current[status.Value]}";
    }

    private void GuestChanged(object sender, SelectionChangedEventArgs args) =>
        RemoveMember.IsEnabled = Guests.SelectedIndex >= 0;

    private void UpdateGuests(PartyMember[] others)
    {
        Guests.Visibility = RemoveMember.Visibility = VisibleWhen(others.Length > 0);
        if (others.Length == 0) RemoveMember.IsEnabled = false;
        if (others.SequenceEqual(guests)) return;
        var index = Guests.SelectedIndex;
        var selectedId = index >= 0 && index < guests.Length ? guests[index].Id : (Guid?)null;
        var initial = guests.Length == 0;
        guests = others;
        Guests.ItemsSource = guests.Select(m => m.DisplayName).ToArray();
        Guests.SelectedIndex = initial && guests.Length > 0 ? 0 : Array.FindIndex(guests, m => m.Id == selectedId);
        RemoveMember.IsEnabled = Guests.SelectedIndex >= 0;
        if (pendingGuest.HasValue && guests.All(m => m.Id != pendingGuest)) CancelConfirmation();
    }

    private bool ReadingLatest => ChatScroll.ScrollableHeight - ChatScroll.VerticalOffset <= 12;

    private void ReadChat(object sender, ScrollViewerViewChangedEventArgs args)
    {
        if (ReadingLatest) Unread.Visibility = Visibility.Collapsed;
    }

    private void ShowLatest(object sender, RoutedEventArgs args)
    {
        ChatScroll.ChangeView(null, ChatScroll.ScrollableHeight, null, disableAnimation: true);
        Unread.Visibility = Visibility.Collapsed;
        ChatScroll.Focus(FocusState.Keyboard);
    }

    private void UpdateChat(string messages)
    {
        if (messages == Chat.Text) return;
        bool follow = ReadingLatest;
        var offset = ChatScroll.VerticalOffset;
        Chat.Text = messages;
        Unread.Visibility = VisibleWhen(!follow);
        if (follow) ChatScroll.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!IsLoaded || detached || Chat.Text != messages) return;
            if (ChatScroll.VerticalOffset < offset - 12) Unread.Visibility = Visibility.Visible;
            else ChatScroll.ChangeView(null, ChatScroll.ScrollableHeight, null, disableAnimation: true);
        });
    }
}
