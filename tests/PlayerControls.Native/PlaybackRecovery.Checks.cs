using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Application.Profiles;
using Nuvio.Application.Servers;
using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Servers;
using global::Windows.System;

namespace Nuvio.Desktop.Player
{
    public sealed partial class PlayerView
    {
        private async Task CheckPartyDismissalAsync(MediaFixture media, List<string> results)
        {
            var remote = new HostFixture();
            var service = new PartyService(remote, new("host", 1, "Host", false), TimeProvider.System,
                _ => { }, _ => Task.CompletedTask, () => remote.Audio);
            var item = new PlaybackSession(1, "movie", "movie", "Fixture") { IsCatalog = true };
            await CheckInvitationAsync(item, media, results);
            EnableParty(service, item);
            Width = 1024;
            Height = 576;
            Reveal();
            UpdateLayout();
            if (WatchLabel.Visibility != Visibility.Visible || MediaTitle.Visibility != Visibility.Visible ||
                WatchParty.ActualWidth <= WatchParty.ActualHeight)
                throw new InvalidOperationException("The wide player header did not expose the title and labeled Watch Together control.");
            await CapturePartyAsync("split-player");
            ShowParty(WatchParty, new());
            UpdateLayout();
            if (partyPanel?.FindName("CreateRoom") is not Button create)
                throw new InvalidOperationException("The player did not offer to host a party.");
            var peer = new ButtonAutomationPeer(create);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            for (int i = 0; i < 100 && party!.Snapshot == null; i++) await Task.Delay(25);
            if (party?.Snapshot?.IsHost != true) throw new InvalidOperationException("The party did not start.");
            foreach (var end in new[] { false, true })
            {
                if (!PartyOpen) ShowParty(PartyStatus, new());
                for (int i = 0; i < 100 && partyPanel?.IsLoaded != true; i++) await Task.Delay(25);
                if (partyPanel?.IsLoaded != true) throw new InvalidOperationException("Watch party did not open.");
                if (!end)
                {
                    DesignGallery.CheckHovers(partyPanel, "Watch party", results);
                    await CheckPartyDockAsync(remote, results);
                }
                partyPanel.StartConfirmation(end);
                if (end)
                {
                    IsFullscreen = true;
                    RouteKey(VirtualKey.Escape);
                    if (!PartyOpen || !IsFullscreen) throw new InvalidOperationException("Escape skipped the confirmation.");
                    RouteKey(VirtualKey.GamepadB);
                    if (!IsFullscreen) throw new InvalidOperationException("Closing the party left fullscreen.");
                    IsFullscreen = false;
                }
                else DismissParty(ClosePartyDock, new());
                UpdateLayout();
                if (PartyOpen || Math.Abs(PlayerStage.ActualWidth - ActualWidth) > 1 ||
                    PartyStatus.Visibility != Visibility.Visible || PartyChat.Visibility != Visibility.Visible ||
                    PartyCount.Text != "2" || !AutomationProperties.GetName(PartyStatus).Contains("2"))
                    throw new InvalidOperationException("The compact party controls did not replace the dock.");
                int before = remote.Changes;
                TryPartyControl(paused: true);
                TryPartyControl(position: 12000);
                TryPartyControl(paused: false);
                if (remote.Changes != before + 3 || !party.CanControl || party.Snapshot?.Members.Length != 2 ||
                    media.Snapshot.IsPaused || media.Snapshot.Position.TotalSeconds < 12)
                    throw new InvalidOperationException("Dismissing a pending confirmation blocked host controls.");
            }
            results.Add("Closing a room or guest confirmation preserves host pause, seek and play");
            results.Add("Guest selection follows member IDs and older messages keep their reading position");
            await CheckPartyVoiceAsync(results);

            var original = party;
            var suspended = TakeParty() ?? throw new InvalidOperationException("Switching sources dropped the party.");
            if (original.Voice != null || PartyContent.Child != null)
                throw new InvalidOperationException("The old player kept the voice channel or a parented party panel.");
            using var next = new MediaFixture();
            var replacement = new PlayerView(next, "Another source");
            try
            {
                replacement.EnableParty(service, item with { VideoId = "other" }, suspended);
                replacement.TryPartyControl(paused: true, position: 54000);
                if (replacement.party != original || replacement.partyPanel != suspended.Panel ||
                    next.Snapshot.Position.TotalSeconds != 54 || media.Snapshot.IsPaused)
                    throw new InvalidOperationException("The new source did not inherit exclusive playback control.");
                replacement.RetryRequested += () => { };
                replacement.ShowRecovery("Fixture failure");
                await original.PlaybackAsync(true, 62000);
                if (next.Snapshot.Position.TotalSeconds != 54)
                    throw new InvalidOperationException("A failed source kept receiving party commands.");
                var retry = replacement.TakeParty() ?? throw new InvalidOperationException("Recovery dropped the party.");
                EnableParty(service, item, retry);
            }
            finally { replacement.Detach(); }
            if (party != original || partyPanel != suspended.Panel || !partyPanel.HeartbeatActive ||
                party.Snapshot?.IsHost != true || media.Snapshot.Position.TotalSeconds != 62 || !media.Snapshot.IsPaused)
                throw new InvalidOperationException("Retry lost the host seat or the latest room position.");
            TryPartyControl(paused: false);
            if (media.Snapshot.IsPaused) throw new InvalidOperationException("The restored host cannot play.");
            results.Add("Switching sources and retrying a failed player preserve the host, heartbeat and room position");
        }

        private async Task CheckInvitationAsync(PlaybackSession item, MediaFixture media, List<string> results)
        {
            var original = media.Snapshot;
            foreach (bool full in new[] { true, false })
            {
                var remote = new HostFixture(PartyMedia.From(item));
                var service = new PartyService(remote, new("guest", 1, "Guest", false), TimeProvider.System,
                    _ => { }, _ => Task.CompletedTask);
                media.Snapshot = original with { IsReady = false, IsPaused = true };
                EnableParty(service, item);
                var preview = remote.CreateInvitation();
                JoinPartyWhenReady(preview);
                RenderFrame(Environment.TickCount64);
                TogglePlayback();
                if (remote.Previews != 0 || PendingPartyPreview != preview || !media.Snapshot.IsPaused)
                    throw new InvalidOperationException("An invitation started before the player was ready.");
                media.Snapshot = media.Snapshot with { IsReady = true };
                RenderFrame(Environment.TickCount64);
                RenderFrame(Environment.TickCount64);
                SeekTo(12);
                if (remote.Previews != 1 || !media.Snapshot.IsPaused || PendingPartyPreview != preview || _seekAt != 0 ||
                    SeekSlider.IsEnabled || CanBoost)
                    throw new InvalidOperationException("The player did not wait for a single room revalidation.");
                remote.Verified.SetResult(full ? preview with { Members = 6 } : preview);
                for (int i = 0; i < 100 && PendingPartyPreview != null; i++) await Task.Delay(20);
                RenderFrame(Environment.TickCount64);
                // A full room returns to solo playback. A joined guest in this host-only room cannot seek.
                if (PendingPartyPreview != null || Opening.Visibility != Visibility.Collapsed ||
                    SeekSlider.IsEnabled != full || PlayPause.IsEnabled != full ||
                    partyPanel == null || PartyOpen != full || media.Snapshot.IsPaused != full)
                    throw new InvalidOperationException("An invitation did not show a failure or follow the host.");
                if (full)
                {
                    if (party!.Snapshot != null || partyPanel.FindName("Notice") is not FrameworkElement { Visibility: Visibility.Visible })
                        throw new InvalidOperationException("A full room did not explain why joining failed.");
                    await CapturePartyAsync("full");
                }
                else if (party!.Snapshot?.IsHost != false || !partyPanel.HeartbeatActive || media.Snapshot.Position.TotalSeconds < 72)
                    throw new InvalidOperationException("Invitation did not seek to host playback as a guest.");
                CloseParty();
            }
            media.Snapshot = original;
            RenderFrame(Environment.TickCount64);
            results.Add("Invitations wait for playback readiness, recheck room capacity, expose errors and sync before playback");
        }

        private async Task CheckPartyDockAsync(HostFixture remote, List<string> results)
        {
            Width = 1160;
            Height = 660;
            UpdateLayout();
            if (MenuOpen || PlayerStage.ActualWidth < 500 || PartyDock.ActualWidth < 320 ||
                Math.Abs(PlayerStage.ActualWidth + PartyDock.ActualWidth - ActualWidth) > 1 ||
                Captions.MaxWidth > PlayerStage.ActualWidth || PlayerStage.ActualHeight != PartyDock.ActualHeight)
                throw new InvalidOperationException("The sidebar did not reserve video and caption space.");
            await CapturePartyAsync("dock");
            Width = 480;
            UpdateLayout();
            if (PlayerStage.ActualHeight < 200 || Math.Abs(PlayerStage.ActualHeight + PartyDock.ActualHeight - ActualHeight) > 1)
                throw new InvalidOperationException("The narrow watch party did not fit below the video.");
            await CapturePartyAsync("stacked");
            Width = 380;
            Height = 338;
            UpdateLayout();
            if (PartyShade.Visibility != Visibility.Visible || PartyDock.ActualWidth > ActualWidth || !PartyHasFocus())
                throw new InvalidOperationException("The smallest player did not contain its dismissible party pane.");
            await CapturePartyAsync("small");
            DismissParty(ClosePartyDock, new());
            Width = 1160;
            Height = 660;
            remote.IncludeMessages = true;
            await party!.RefreshAsync();
            TryPartyControl(paused: false);
            UpdateLayout();
            if (UnreadBadge.Visibility != Visibility.Visible || UnreadCount.Text != "2" ||
                !AutomationProperties.GetName(PartyChat).Contains(UiStrings.Current[LabelKey.PartyChatNewMessages]))
                throw new InvalidOperationException("The collapsed chat did not announce new messages.");
            await CapturePartyAsync("closed");
            if (PartyBar.Margin.Left + PartyBar.ActualWidth + Header.ActualWidth + TopBar.Margin.Right > ActualWidth)
                throw new InvalidOperationException("Compact watch party controls overlap the player header.");
            DesignGallery.CheckHovers(PartyBar, "Compact watch party", results);
            PartyChat.Focus(FocusState.Keyboard);
            ShowParty(PartyChat, new());
            UpdateLayout();
            for (int i = 0; i < 100 && UnreadBadge.Visibility == Visibility.Visible; i++) await Task.Delay(20);
            if (UnreadBadge.Visibility == Visibility.Visible) throw new InvalidOperationException("Opening the latest chat kept it unread.");
            await CapturePartyAsync("chat");
            if (!PartyHasFocus() || FocusManager.GetFocusedElement(XamlRoot) is not TextBox { Name: "Message" } ||
                RouteKey(VirtualKey.Space) || RouteKey(VirtualKey.F) ||
                RouteKey(VirtualKey.K) || RouteKey(VirtualKey.Left) || RouteKey(VirtualKey.Number3))
                throw new InvalidOperationException("The player consumed typing or navigation in the party sidebar.");
            _overlay.Hover = false;
            RefreshOverlays(_player.Snapshot, Environment.TickCount64 + 4000);
            if (!PartyHasFocus() || Chrome.IsHitTestVisible)
                throw new InvalidOperationException("Idle playback stole focus from the party or pinned player controls.");
            RouteKey(VirtualKey.Escape);
            if (PartyOpen || !ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), PartyChat))
                throw new InvalidOperationException("Escape did not restore focus to the chat shortcut.");
            ShowParty(PartyStatus, new());
            var people = new ButtonAutomationPeer((Button)partyPanel!.FindName("PeopleTab"));
            ((IInvokeProvider)people.GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(80);
            if (partyPanel.FindName("PeoplePage") is not FrameworkElement { Visibility: Visibility.Visible })
                throw new InvalidOperationException("The people tab did not show the room.");
            await CapturePartyAsync("people");
            await partyPanel.CheckSocialAsync(CapturePartyAsync, results);
            Focus(FocusState.Programmatic);
            if (!RouteKey(VirtualKey.K) || !PartyOpen)
                throw new InvalidOperationException("The dock blocked the player's keyboard controls.");
            RouteKey(VirtualKey.K);
            results.Add("Watch party adapts beside or below video and preserves caption width, keyboard focus and player shortcuts");
        }

        private async Task CheckPartyVoiceAsync(List<string> results)
        {
            async Task InvokeVoiceAsync(string name)
            {
                var peer = new ButtonAutomationPeer((Button)partyPanel!.FindName(name));
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(80);
            }
            if (PartyVoice.Visibility != Visibility.Visible) throw new InvalidOperationException("Missing voice shortcut.");
            ShowParty(PartyVoice, new());
            UpdateLayout();
            await InvokeVoiceAsync("JoinVoice");
            if (party?.Voice is not { Connected: true, Muted: true } || LiveMic.Visibility == Visibility.Visible)
                throw new InvalidOperationException("Joining voice did not start muted.");
            var roster = (StackPanel)partyPanel!.FindName("VoiceRoster");
            var labels = roster.Children.OfType<Grid>().SelectMany(row => row.Children.OfType<StackPanel>())
                .SelectMany(info => info.Children.OfType<TextBlock>()).Select(text => text.Text).ToArray();
            if (roster.Children.Count != 2 || !labels.Contains(UiStrings.Current[LabelKey.PartySpeaking]) ||
                !labels.Contains(UiStrings.Current[LabelKey.ComposePlayerMuted]))
                throw new InvalidOperationException("The voice roster did not show a muted host and speaking guest.");
            await CapturePartyAsync("voice");
            await InvokeVoiceAsync("Mic");
            if (party.Voice.Muted || LiveMic.Visibility != Visibility.Visible)
                throw new InvalidOperationException("An active microphone has no mute shortcut.");
            ToggleCompact();
            var exit = UiStrings.Current[LabelKey.WindowsExitPip];
            for (int i = 0; i < 80 && AutomationProperties.GetName(PictureInPicture) != exit; i++) await Task.Delay(25);
            Width = 320;
            Height = 220;
            UpdateLayout();
            if (!_compact || PartyOpen || PartyStatus.Visibility == Visibility.Visible ||
                PartyBar.Margin.Left + PartyBar.ActualWidth + Header.ActualWidth + TopBar.Margin.Right > ActualWidth ||
                LiveMic.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Picture in picture failed to reserve space for the live microphone.");
            await CapturePartyAsync("pip");
            LockControls(LockPlayer, new());
            MutePartyMic(LiveMic, new());
            for (int i = 0; i < 80 && LiveMic.Visibility == Visibility.Visible; i++) await Task.Delay(25);
            if (!party.Voice.Muted || LiveMic.Visibility == Visibility.Visible)
                throw new InvalidOperationException("Locked picture in picture blocked muting the microphone.");
            UnlockControls();
            ToggleCompact();
            Width = 1160;
            Height = 660;
            for (int i = 0; i < 80 && AutomationProperties.GetName(PictureInPicture) == exit; i++) await Task.Delay(25);
            UpdateLayout();
            if (PartyOpen || PartyVoice.Visibility != Visibility.Visible ||
                !AutomationProperties.GetName(PartyVoice).Contains(UiStrings.Current[LabelKey.ComposePlayerMuted]))
                throw new InvalidOperationException($"Leaving picture in picture lost the muted voice indicator ({_compact}, {PlayerStage.ActualWidth}, {PartyVoice.Visibility}, {AutomationProperties.GetName(PartyVoice)}).");
            await CapturePartyAsync("muted");
            results.Add("The voice roster distinguishes a speaking guest from the muted host");
            results.Add("Voice starts muted and a live microphone stays accessible through picture in picture and lock");
        }

        private async Task CapturePartyAsync(string name)
        {
            if (Environment.GetEnvironmentVariable("NUVIO_CAPTURE_PARTY") != "1") return;
            await Task.Delay(320);
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(this, (int)ActualWidth, (int)ActualHeight);
            await Integration.UpdatesDialog.SaveImage(bitmap,
                Path.Combine(AppContext.BaseDirectory, $"party-{UiStrings.Current.Locale}-{name}.png"));
        }

        private sealed class SilentVoice : IVoiceChannel, IPartyAudio
        {
            public VoicePacket? Roster { get; set; }
            public void Dispose() { }
            public void Play(Guid member, byte[] pcm) { }
            public void Silence() { }
            public Task SendAsync(byte[] pcm, CancellationToken ct) => throw new NotSupportedException();
            public Task StateAsync(bool muted, bool deafened, bool speaking, CancellationToken ct) => Task.CompletedTask;
            public Task<VoicePacket> ReceiveAsync(CancellationToken ct)
            {
                if (Roster is not { } first) return new TaskCompletionSource<VoicePacket>().Task.WaitAsync(ct);
                Roster = null;
                return Task.FromResult(first);
            }
            public async IAsyncEnumerable<byte[]> CaptureAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
            {
                await Task.Delay(Timeout.Infinite, ct);
                yield break;
            }
        }

        private sealed class HostFixture(PartyMedia? invitation = null) :
            IPartyRemote, IPartyVoiceRemote, IPartyRealtimeRemote, IPartyChannel
        {
            private readonly bool guest = invitation != null;
            private readonly Guid id = Guid.NewGuid();
            private readonly PartyMember[] members = [new(Guid.NewGuid(), "Host"), new(Guid.NewGuid(), "Guest")];
            private PartyMedia? media = invitation;
            private PartyPlayback? playback;
            public bool PartiesEnabled => true;
            public bool VoiceEnabled => true;
            public Task<IPartyChannel> ConnectPartyAsync(Guid room, Guid seat, CancellationToken ct) =>
                Task.FromResult<IPartyChannel>(this);
            public Task TrackAsync(PartyPresence presence, CancellationToken ct) => Task.CompletedTask;
            public Task ReactAsync(PartyReaction reaction, CancellationToken ct) => Task.CompletedTask;
            private bool sentPresence;
            public Task<PartyUpdate> ReceiveAsync(CancellationToken ct)
            {
                if (sentPresence || guest) return new TaskCompletionSource<PartyUpdate>().Task.WaitAsync(ct);
                sentPresence = true;
                return Task.FromResult<PartyUpdate>(new PartyUpdate.Presence(new Dictionary<Guid, PartyPresence>
                {
                    [members[1].Id] = new(PartyReadiness.Loading, media?.Key)
                }));
            }
            public void Dispose() { }
            public SilentVoice Audio { get; } = new();
            public Task<IVoiceChannel> ConnectVoiceAsync(Guid room, Guid seat, CancellationToken ct)
            {
                Audio.Roster = new(seat, Members: members.Select(member =>
                    new VoiceMember(member.Id, member.DisplayName, member.Id == seat, false, member.Id != seat)).ToArray());
                return Task.FromResult<IVoiceChannel>(Audio);
            }
            public int Changes { get; private set; }
            public int Previews { get; private set; }
            public bool IncludeMessages { get; set; }
            public PartyPreview CreateInvitation() => new(media, members[0], 1, 6) { Code = "ABC234" };
            public TaskCompletionSource<PartyPreview> Verified { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public Task<long> ClockAsync(CancellationToken ct) => Task.FromResult(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            public Task<PartySnapshot> UpdateRoomAsync(RoomRequest request, CancellationToken ct)
            {
                if (request.Action is RoomAction.End or RoomAction.Remove or RoomAction.TransferHost)
                    throw new InvalidOperationException("Unconfirmed action.");
                if (request.Action == RoomAction.ChangePlayback) Changes++;
                media ??= request.Media!;
                playback = request.Playback ?? playback;
                if (request.Action == RoomAction.Join)
                    playback = new(1, false, 72000, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), MediaKey: media.Key);
                var room = new PartyRoom(id, "ABC234", members[0].Id, true, media, playback, 6);
                var seat = guest ? members[1].Id : members[0].Id;
                return Task.FromResult(new PartySnapshot(room, members, seat, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            }

            public Task<PartyPreview> PreviewAsync(string code, CancellationToken ct)
            {
                Previews++;
                return Verified.Task.WaitAsync(ct);
            }
            public Task<PartyMessage[]> MessagesAsync(Guid room, string device, long after, CancellationToken ct) =>
                Task.FromResult<PartyMessage[]>(!IncludeMessages || after != 0 ? [] :
                [
                    new(101, members[1].Id, "Guest", "Ready for the next episode?", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), false),
                    new(102, members[0].Id, "Host", "Yes, I just found my headphones.", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), true),
                    new(103, members[1].Id, "Guest", "Great!", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), false)
                ]);
            public Task<PartyMessage> SendMessageAsync(Guid room, string device, string text, Guid clientId, CancellationToken ct) =>
                throw new NotSupportedException();
        }
    }
}

namespace Nuvio.Desktop.Party
{
    public sealed partial class PartyPanel
    {
        internal bool HeartbeatActive => !detached && timer.IsEnabled;

        internal async Task CheckSocialAsync(Func<string, Task> capture, List<string> results)
        {
            session.MaintainRealtime();
            RefreshSocialState();
            MarkAway.IsChecked = true;
            ToggleAway(MarkAway, new());
            if (session.Readiness(session.Snapshot!.MemberId!.Value) != PartyReadiness.Away ||
                session.ReadyCount != 0 || session.AllReady)
                throw new InvalidOperationException("Away did not update the ready count.");
            MarkAway.IsChecked = false;
            ToggleAway(MarkAway, new());
            WaitForEveryone(HoldRoom, new());
            session.Follow(force: true);
            RefreshSocialState();
            UpdateLayout();
            if (session.Snapshot.Party?.Playback is not { Waiting: true, Paused: true } ||
                session.ReadyCount != 1 || !PeopleTitle.Text.EndsWith("1/2") || !RoomInfo.Text.EndsWith("1/2") ||
                StartTogether.Visibility != Visibility.Visible ||
                !Equals(StartTogether.Content, UiStrings.Current[LabelKey.PartyPlayAnyway]))
                throw new InvalidOperationException($"The host could not hold the room for a missing viewer. Waiting {session.Snapshot.Party?.Playback?.Waiting}, paused {session.Snapshot.Party?.Playback?.Paused}, ready {session.ReadyCount}, local {session.Readiness(session.Snapshot.MemberId.Value)}, start {StartTogether.Visibility}, {StartTogether.Content}.");
            await capture("waiting");
            ResumeRoom(StartTogether, new());
            if (session.Snapshot.Party.Playback is not { Waiting: false, Paused: false })
                throw new InvalidOperationException("Play anyway did not release the room.");
            results.Add("Away updates readiness and the host can pause for everyone or resume early");

            SelectTab(SettingsTab);
            UpdateLayout();
            TransferHost(MakeHost, new());
            if (pendingGuest != guests.Single().Id || !Equals(ProceedButton.Content, UiStrings.Current[LabelKey.PartyMakeHost]))
                throw new InvalidOperationException("Host handoff did not require confirmation of the selected member.");
            await capture("transfer");
            CancelConfirmation();
            if (!ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), MakeHost))
                throw new InvalidOperationException("Cancel did not restore host handoff focus.");
            results.Add("Host handoff requires confirmation and restores focus after cancellation");

            OpenChat();
            UpdateLayout();
            if (QuickReactions.Visibility != Visibility.Visible || QuickReactions.Children.Count != 6)
                throw new InvalidOperationException("Missing quick reactions on a connected room.");
            var chatCount = Chat.Children.Count;
            var button = QuickReactions.Children.OfType<Button>().Single(b =>
                AutomationProperties.GetAutomationId(b) == "PartyReactionClap");
            var peer = new ButtonAutomationPeer(button);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            for (int i = 0; i < 60 && ReactionLayer.Children.Count == 0; i++) await Task.Delay(20);
            if (ReactionLayer.Children.Count != 1 || !AutomationProperties.GetName(ReactionLayer.Children[0])
                .Contains(UiStrings.Current[LabelKey.PartyClap]) || Chat.Children.Count != chatCount || UnreadCount != 0)
                throw new InvalidOperationException("The live reaction was missing or added to chat.");
            await capture("reaction");
            ShowReactions.IsChecked = false;
            ToggleReactions(ShowReactions, new());
            ReceiveReaction(guests.Single().Id, PartyReaction.Fire);
            if (QuickReactions.Visibility == Visibility.Visible || ReactionLayer.Children.Count != 0)
                throw new InvalidOperationException("Disabling reactions did not clear and hide them.");
            ShowReactions.IsChecked = true;
            ToggleReactions(ShowReactions, new());
            results.Add("Reactions appear over the video, stay out of chat and respect the local preference");
        }

        internal void StartConfirmation(bool end)
        {
            Render();
            SelectTab(SettingsTab);
            UpdateLayout();
            if (!end)
            {
                var guest = guests.Single();
                var other = new PartyMember(Guid.NewGuid(), guest.DisplayName);
                UpdateGuests([other, guest]);
                if (Guests.SelectedIndex != 1) throw new InvalidOperationException("A join stole the guest selection.");
                UpdateGuests([guest, other]);
                if (Guests.SelectedIndex != 0) throw new InvalidOperationException("Reordering lost the selected guest.");
                Remove(RemoveMember, new());
                if (pendingGuest != guest.Id || !ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), CancelButton))
                    throw new InvalidOperationException($"Removing a guest should capture the ID and focus Cancel. ID match {pendingGuest == guest.Id}, focus {(FocusManager.GetFocusedElement(XamlRoot) as FrameworkElement)?.Name}");
                CancelConfirmation();
                if (!ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), RemoveMember))
                    throw new InvalidOperationException("Cancel did not return focus to Remove.");
                Remove(RemoveMember, new());
                UpdateGuests([other]);
                if (confirm != null || Guests.SelectedIndex != -1 || RemoveMember.IsEnabled)
                    throw new InvalidOperationException("Another guest was targeted after a departure.");
                UpdateGuests([]);
                Render();
                OpenChat();
                var messages = Enumerable.Range(1, 50).Select(i =>
                    new PartyMessage(i, guest.Id, guest.DisplayName, $"Message {i}", joinedAt + i, false)).ToArray();
                UpdateChat(messages);
                ChatScroll.UpdateLayout();
                ChatScroll.ChangeView(null, 0, null, disableAnimation: true);
                UpdateChat([.. messages, messages[0] with { Id = 51 }]);
                if (Unread.Visibility != Visibility.Visible || UnreadCount != 1 || ChatScroll.VerticalOffset != 0)
                    throw new InvalidOperationException("Chat moved while reading old messages.");
                ShowLatest(Unread, new());
                if (Unread.Visibility == Visibility.Visible) throw new InvalidOperationException("Unread marker stayed visible.");
                SetVisible(false);
                UpdateChat([messages[0] with { Id = 0, SentAt = joinedAt - 1 }, .. messages,
                    messages[0] with { Id = 51 }, messages[0] with { Id = 52, Mine = true }]);
                UpdateChat([.. displayed, messages[0] with { Id = 53 }]);
                if (UnreadCount != 1) throw new InvalidOperationException("Hidden chat must count only new messages from others.");
                SetVisible(true);
                SelectTab(SettingsTab);
                UpdateLayout();
            }
            if (end) End(EndRoom, new());
            else Remove(RemoveMember, new());
            var expected = UiStrings.Current[end ? LabelKey.PartyEnd : LabelKey.ActionRemove];
            if (confirm == null || Controls.IsEnabled || !Equals(ProceedButton.Content, expected))
                throw new InvalidOperationException("Expected an explicit confirmation for the selected action.");
        }
    }
}

namespace Nuvio.Desktop.Servers
{
    public sealed partial class ServersView
    {
        internal static async Task CheckRetryAsync(Window window, List<string> results)
        {
            var fixture = new DirectoryFixture();
            var view = new ServersView(new ServerService(fixture, fixture, 1, TimeProvider.System));
            bool exited = false;
            view.BackRequested += (_, _) => exited = true;
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = view;
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            view.Search("fixture");
            DesignGallery.CheckHovers(view, "Media servers", results);
            await view.OpenRowAsync(view.rows.Single());
            if (view.SearchText != "") throw new InvalidOperationException("Server navigation reused the parent filter.");
            var first = view.rows.Single();
            view.Search("movie");
            for (int i = 0; i < 120 && view.retry == null; i++) await Task.Delay(25);
            if (view.retry == null || view.rows.Single() != first || fixture.Cursors.Count != 2)
                throw new InvalidOperationException("An underfilled directory should request the next page once and offer retry.");
            DesignGallery.CheckHovers(view, "Server directory and retry", results);
            await view.retry();
            if (view.rows.Count != 2 || !ReferenceEquals(first, view.rows[0]) || view.next != null ||
                !fixture.Cursors.SequenceEqual(new string?[] { null, "two", "two" }))
                throw new InvalidOperationException("Retry did not append the failed page exactly once.");
            if (!ReferenceEquals(view.Browser.Items.Single(), view.rows.Last()))
                throw new InvalidOperationException("Server search did not include the newly loaded page.");
            view.Search("");
            results.Add("Server search follows pagination and clears on navigation");
            await view.OpenRowAsync(view.rows.Last());
            if (view.retry == null) throw new InvalidOperationException("No retry on failed Play.");
            await view.retry();
            if (!fixture.Plays.SequenceEqual(new[] { "video", "video" }) || view.rows.Count != 2)
                throw new InvalidOperationException("Retry did not open the original media item.");
            var waiting = view.OpenRowAsync(first);
            view.GoBack();
            await waiting.WaitAsync(TimeSpan.FromSeconds(5));
            if (exited || view.rows.Count != 2 || view.trail.Length != 0)
                throw new InvalidOperationException("Back skipped the current server directory.");
            results.Add("Server retry repeats page and playback requests, Back cancels an outstanding navigation");

            fixture.LongDirectory = true;
            await view.LoadAsync(view.selected, []);
            view.UpdateLayout();
            await Task.Delay(100);
            if (view.pageLoad != null) throw new InvalidOperationException("The entire directory was requested before scrolling.");
            view.Browser.ScrollIntoView(view.rows.Last());
            for (int i = 0; i < 120 && view.pageLoad == null; i++) await Task.Delay(25);
            if (view.pageLoad == null || !view.Browser.IsEnabled || fixture.Cursors.Last() != "tail")
                throw new InvalidOperationException("Scrolling to the end should request another page without disabling the list.");
            view.GoBack();
            for (int i = 0; i < 120 && (view.pageLoad != null || view.work != null); i++) await Task.Delay(25);
            if (view.pageLoad != null || view.selected != null || view.retry != null || view.rows.Single().Connection == null)
                throw new InvalidOperationException("Back should cancel the automatic page and return to the server list.");
            results.Add("Server directories load near the end, remain interactive and cancel background pages on Back");
            window.Content = null;
        }

        private sealed class DirectoryFixture : IServerProvider, IProfileSnapshot<ServerState>
        {
            public List<string?> Cursors { get; } = [];
            public bool LongDirectory { get; set; }
            public List<string> Plays { get; } = [];
            public Task<ServerState?> LoadAsync(CancellationToken ct) =>
                Task.FromResult<ServerState?>(new([new(new(Guid.NewGuid(), ServerKind.Jellyfin, "https://example.test",
                    "Local fixture", "Guest"), "test", "guest", "fixture")]));
            public Task SaveAsync(ServerState state, CancellationToken ct) => throw new NotSupportedException();
            public Task<ServerConnection> ConnectAsync(ServerLogin login, DateTimeOffset now, CancellationToken ct) =>
                throw new NotSupportedException();
            public Task<ServerConnection> RefreshAsync(ServerConnection server, DateTimeOffset now, CancellationToken ct) =>
                throw new NotSupportedException();
            public Task SetPlayedAsync(ServerConnection server, string episodeId, bool played, CancellationToken ct) =>
                throw new NotSupportedException();
            public async Task<ServerPage> BrowseAsync(ServerConnection server, ServerItem? parent, string? cursor, CancellationToken ct)
            {
                Cursors.Add(cursor);
                if (parent != null || cursor == "tail") await Task.Delay(Timeout.Infinite, ct);
                if (LongDirectory) return new(Enumerable.Range(1, 80).Select(i =>
                    new ServerItem($"movie-{i}", $"Movie {i}", ServerItemKind.Movie)).ToArray(), "tail");
                if (cursor == null) return new([new("folder", "Folder", ServerItemKind.Library)], "two");
                if (Cursors.Count == 2) throw new ServerException(ServerFailure.Offline);
                return new([new("video", "Movie", ServerItemKind.Movie)], "two");
            }

            public Task<IServerStream> OpenAsync(ServerConnection server, ServerItem item, CancellationToken ct)
            {
                Plays.Add(item.Id);
                throw new ServerException(ServerFailure.Offline);
            }
        }
    }
}
