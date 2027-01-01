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
    private Button? confirmationOrigin;
    private Guid? pendingGuest;
    private long nextRefresh;
    private VoiceMember[]? displayedVoiceMembers;
    private bool detached;
    private bool busy;
    private bool refreshing;
    internal event Action<bool>? MicrophoneChanged;
    internal event Action? StatusChanged;

    public PartyPanel(PartyService party) : this(party.Open()) { }

    internal PartyPanel(PartySession session)
    {
        this.session = session;
        InitializeComponent();
        Loaded += (_, _) => RoomGlow.Follow(Poster);
        Heading.Visibility = VisibleWhen(session.IsCompanion);
        var strings = UiStrings.Current;
        shown = session.IsCompanion;
        Intro.Text = session.IsCompanion
            ? strings[LabelKey.PartyInviteHint] + " " + strings[LabelKey.PartyHostHint]
            : strings[LabelKey.PartyStartDescription] + " " + strings[LabelKey.PartyInviteHint];
        CreateRoom.Visibility = EntryDivider.Visibility = VisibleWhen(!session.IsCompanion);
        if (session.IsCompanion) PreviewButton.Style = DesignMetrics.Style("WrappedDialogPrimaryAction");
        else Watch.Content = strings[LabelKey.PartyJoinAction];
        ConfigureTabs();
        ConfigureReactions();
        timer.Tick += Tick;
        session.RealtimeChanged += RealtimeChanged;
        session.EpisodeChanged += Render;
    }

    private static Visibility VisibleWhen(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public void Detach()
    {
        if (detached) return;
        detached = true;
        StopArtwork();
        timer.Stop();
        timer.Tick -= Tick;
        session.RealtimeChanged -= RealtimeChanged;
        session.EpisodeChanged -= Render;
        session.ReactionReceived -= ReceiveReaction;
        ClearReactions();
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
        RefreshSocialState();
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
        VoicePage.IsEnabled = session.Connected;
        var voice = session.Voice;
        var joined = voice is { Connected: true };
        displayedVoiceMembers = joined ? voice!.Members : null;
        LiveMute.Visibility = VisibleWhen(joined && !voice!.Muted);
        MicrophoneChanged?.Invoke(joined && !voice!.Muted);
        VoiceInfo.Visibility = Visibility.Visible;
        JoinVoice.Visibility = VisibleWhen(!joined);
        VoiceActions.Visibility = VisibleWhen(joined);
        RenderPeople();
        StatusChanged?.Invoke();
        if (voice is not { Connected: true })
        {
            VoiceInfo.Text = UiStrings.Current[voice == null ? LabelKey.WindowsVoiceHint : LabelKey.WindowsVoiceOffline];
            return;
        }
        Mic.Visibility = VisibleWhen(voice.Muted && !voice.Deafened);
        Mic.Content = UiStrings.Current[LabelKey.WindowsUnmuteMic];
        Deafen.Content = UiStrings.Current[voice.Deafened ? LabelKey.WindowsListen : LabelKey.WindowsSilence];
        VoiceInfo.Text = UiStrings.Current[voice.Deafened ? LabelKey.PartyDeafened : LabelKey.ComposePlayerMuted];
        VoiceInfo.Visibility = VisibleWhen(voice.Muted);
    }

    private void Permissions(object sender, RoutedEventArgs args) => Run(() => session.SetHostOnlyAsync(HostOnly.IsChecked == true));
    private void TogglePlayback(object sender, RoutedEventArgs args) => ChangePlayback(session.Snapshot?.Party?.Playback?.Paused != true, null);
    private void Rewind(object sender, RoutedEventArgs args) => Skip(-10000);
    private void Forward(object sender, RoutedEventArgs args) => Skip(10000);
    private void Skip(long delta) => ChangePlayback(null, (session.Snapshot?.Party?.Playback?.Position(session.RoomTime) ?? 0) + delta);

    internal void ChangePlayback(bool? paused, long? position) => Run(() => session.PlaybackAsync(paused, position));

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

    private void TransferHost(object sender, RoutedEventArgs args)
    {
        if (Guests.SelectedIndex < 0 || Guests.SelectedIndex >= guests.Length) return;
        var guest = guests[Guests.SelectedIndex];
        Ask(UiStrings.Current.Format(LabelKey.PartyMakeHostPrompt, guest.DisplayName),
            () => session.TransferHostAsync(guest.Id), guest.Id, transfer: true);
    }

    private void Ask(string prompt, Func<Task> action, Guid? guest = null, bool transfer = false)
    {
        pendingGuest = guest;
        confirm = action;
        confirmationOrigin = transfer ? MakeHost : guest.HasValue ? RemoveMember : EndRoom;
        ProceedButton.Content = UiStrings.Current[transfer ? LabelKey.PartyMakeHost :
            guest.HasValue ? LabelKey.ActionRemove : LabelKey.PartyEnd];
        ProceedButton.Foreground = Ink(transfer ? "PrimaryText" : "ErrorText");
        Controls.Opacity = 0;
        Controls.IsEnabled = false;
        Confirm.Visibility = Visibility.Visible;
        Prompt.Text = prompt;
        Confirm.UpdateLayout();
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
        var previous = confirmationOrigin!;
        confirmationOrigin = null;
        pendingGuest = null;
        Confirm.Visibility = Visibility.Collapsed;
        Controls.Opacity = 1;
        Controls.IsEnabled = !busy;
        Controls.UpdateLayout();
        if (IsLoaded && previous.IsEnabled && previous.Visibility == Visibility.Visible)
            previous.Focus(FocusState.Keyboard);
    }

    internal bool CancelPrompt()
    {
        if (confirm == null) return false;
        CancelConfirmation();
        return true;
    }

    private void Run(Func<Task> action) => _ = RunAsync(action);

    private async Task<bool> RunAsync(Func<Task> action)
    {
        if (detached || busy || confirm != null) return false;
        busy = true;
        Controls.IsEnabled = false;
        Working.Visibility = Visibility.Visible;
        Working.IsIndeterminate = true;
        Notify("");
        try
        {
            await action();
            return !detached;
        }
        catch (PartyException error) { Notify(error.Message); }
        catch (OperationCanceledException) { }
        finally
        {
            busy = false;
            if (!detached)
            {
                Working.IsIndeterminate = false;
                Working.Visibility = Visibility.Collapsed;
                Controls.IsEnabled = true;
                Render();
            }
        }
        return false;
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
            if (session.IsCompanion) Height = double.NaN;
            Entry.Visibility = Visibility.Visible;
            guests = [];
            Guests.ItemsSource = null;
            ResetChat();
            ClearReactions();
            ShowReactions.IsChecked = true;
            Message.Text = "";
            return;
        }
        if (!timer.IsEnabled)
        {
            ClearPreview();
            // ProfileDialogLayout bounds this height on resize so the composer stays on screen.
            if (session.IsCompanion) Height = 530;
            joinedAt = state.ServerTimeMs;
            SelectTab(state.IsHost ? SettingsTab : ChatTab);
            timer.Start();
        }
        Active.Visibility = Visibility.Visible;
        Entry.Visibility = Visibility.Collapsed;
        Code.Text = "";
        RoomCode.Text = room.Code.Insert(3, " ");
        RenderReadiness();
        UpdateReactions();
        ChatStatus.Visibility = VisibleWhen(session.ChatUnavailable);
        Access.Text = UiStrings.Current[!session.Connected ? LabelKey.PartyReconnecting :
            room.HostOnly ? LabelKey.PartyHostOnlyNote : LabelKey.PartyControlEveryone];
        Access.Visibility = VisibleWhen(!session.Connected || !state.IsHost);
        Transport.Visibility = VisibleWhen(session.CanControl && room.Playback?.Waiting != true);
        Pause.Content = UiStrings.Current[room.Playback?.Paused == true ? LabelKey.ActionPlay : LabelKey.ComposeActionPause];
        HostControls.Visibility = EndRoom.Visibility = VisibleWhen(session.Connected && state.IsHost);
        HostOnly.IsChecked = room.HostOnly;
        UpdateGuests(state.Members.Where(m => m.Id != state.MemberId).ToArray());
        if (!session.Connected || !state.IsHost) CancelConfirmation();
        UpdateChat(session.Chat);
    }

    private void GuestChanged(object sender, SelectionChangedEventArgs args) =>
        MakeHost.IsEnabled = RemoveMember.IsEnabled = Guests.SelectedIndex >= 0;

    private void UpdateGuests(PartyMember[] others)
    {
        Guests.Visibility = MakeHost.Visibility = RemoveMember.Visibility = VisibleWhen(others.Length > 0);
        if (others.Length == 0) MakeHost.IsEnabled = RemoveMember.IsEnabled = false;
        if (others.SequenceEqual(guests)) return;
        var index = Guests.SelectedIndex;
        var selectedId = index >= 0 && index < guests.Length ? guests[index].Id : (Guid?)null;
        var initial = guests.Length == 0;
        guests = others;
        Guests.ItemsSource = guests.Select(m => m.DisplayName).ToArray();
        Guests.SelectedIndex = initial && guests.Length > 0 ? 0 : Array.FindIndex(guests, m => m.Id == selectedId);
        MakeHost.IsEnabled = RemoveMember.IsEnabled = Guests.SelectedIndex >= 0;
        if (pendingGuest.HasValue && guests.All(m => m.Id != pendingGuest)) CancelConfirmation();
    }
}
