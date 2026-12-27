using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Party;
using Nuvio.Domain.Party;

namespace Nuvio.Desktop.Party;

public sealed partial class PartyPanel : UserControl
{
    private readonly PartySession session;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private PartyMember[] guests = [];
    private Func<Task>? confirm;
    private int ticks;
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
        Intro.Text = session.IsCompanion
            ? "Join as a companion to chat and control playback when the host allows it. Your profile name is visible to the room."
            : "Start a room or join others watching the same title and episode. Your profile name and title are visible to the room. Everyone plays their own video.";
        CreateRoom.Visibility = VisibleWhen(!session.IsCompanion);
        timer.Tick += Tick;
    }

    private static Visibility VisibleWhen(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public void Detach()
    {
        if (detached) return;
        detached = true;
        timer.Stop();
        timer.Tick -= Tick;
        _ = session.DisposeAsync();
    }

    private async void Tick(object? sender, object args)
    {
        if (detached) return;
        session.Follow();
        if (busy || refreshing || --ticks > 0) return;
        refreshing = true;
        try
        {
            await session.RefreshAsync();
            ticks = 6;
        }
        catch (OperationCanceledException) { }
        catch (PartyException error)
        {
            ticks = 16;
            if (error.Closed || session.Connected) Notify(error.Message);
        }
        finally
        {
            refreshing = false;
            if (!detached) Render();
        }
    }

    private void StartParty(object sender, RoutedEventArgs args) => Run(session.CreateAsync);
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
        MicrophoneChanged?.Invoke(joined && !voice!.Muted);
        JoinVoice.Visibility = VisibleWhen(!joined);
        VoiceActions.Visibility = VisibleWhen(joined);
        if (voice is not { Connected: true })
        {
            VoiceInfo.Text = voice == null ? "Listen to other Windows participants. Your microphone stays off until you unmute."
                : "Voice disconnected. Check your microphone or connection, then rejoin.";
            return;
        }
        Mic.IsEnabled = !voice.Deafened;
        Mic.Content = voice.Muted ? "Unmute microphone" : "Mute microphone";
        Deafen.Content = voice.Deafened ? "Hear the room" : "Deafen and mute";
        VoiceInfo.Text = string.Join(" · ", voice.Members.Select(m => m.DisplayName +
            (m.Deafened ? " (deafened)" : m.Muted ? " (muted)" : "")));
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

    private void Leave(object sender, RoutedEventArgs args) => Run(() => session.LeaveAsync());
    private void End(object sender, RoutedEventArgs args) => Ask("End this room for everyone?", () => session.LeaveAsync(end: true));

    private void Remove(object sender, RoutedEventArgs args)
    {
        if (Guests.SelectedIndex < 0 || Guests.SelectedIndex >= guests.Length) return;
        var guest = guests[Guests.SelectedIndex];
        Ask($"Remove {guest.DisplayName} from this room?", () => session.RemoveAsync(guest.Id));
    }

    private void Ask(string prompt, Func<Task> action)
    {
        confirm = action;
        Controls.IsEnabled = false;
        Confirm.Visibility = Visibility.Visible;
        Prompt.Text = prompt;
    }

    private void Proceed(object sender, RoutedEventArgs args)
    {
        var action = confirm;
        Cancel(sender, args);
        if (action != null) Run(action);
    }

    private void Cancel(object sender, RoutedEventArgs args)
    {
        confirm = null;
        Confirm.Visibility = Visibility.Collapsed;
        Controls.IsEnabled = true;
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
            if (confirm != null) Cancel(this, null!);
            Active.Visibility = Visibility.Collapsed;
            Entry.Visibility = Visibility.Visible;
            Message.Text = Chat.Text = "";
            return;
        }
        timer.Start();
        Active.Visibility = Visibility.Visible;
        Entry.Visibility = Visibility.Collapsed;
        Code.Text = "";
        RoomCode.Text = room.Code.Insert(3, " ");
        RoomTitle.Text = room.Media.Title;
        Members.Text = string.Join(" · ", state.Members.Select(m => m.DisplayName + (m.Id == room.HostMemberId ? " (host)" : "")));
        Access.Text = !session.Connected ? "Reconnecting…" : room.HostOnly ? "Host controls only" : "Everyone can control playback";
        Transport.Visibility = VisibleWhen(session.CanControl);
        Pause.Content = room.Playback?.Paused == true ? "Play" : "Pause";
        HostControls.Visibility = EndRoom.Visibility = VisibleWhen(session.Connected && state.IsHost);
        HostOnly.IsChecked = room.HostOnly;
        var others = state.Members.Where(m => m.Id != state.MemberId).ToArray();
        Guests.Visibility = RemoveMember.Visibility = VisibleWhen(others.Length > 0);
        if (!others.SequenceEqual(guests))
        {
            guests = others;
            Guests.ItemsSource = guests.Select(m => m.DisplayName).ToArray();
            if (guests.Length != 0) Guests.SelectedIndex = 0;
        }
        var messages = string.Join("\n", session.Chat.Select(m => $"{(m.Mine ? "You" : m.Name)} · {m.Body}"));
        if (messages == Chat.Text) return;
        Chat.Text = messages;
        ChatScroll.DispatcherQueue.TryEnqueue(() => ChatScroll.ChangeView(null, ChatScroll.ScrollableHeight, null));
    }
}
