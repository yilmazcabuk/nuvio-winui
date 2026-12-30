using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Application.Profiles;
using Nuvio.Application.Servers;
using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Servers;

namespace Nuvio.Desktop.Player
{
    public sealed partial class PlayerView
    {
        private async Task CheckPartyDismissalAsync(MediaFixture media, List<string> results)
        {
            var remote = new HostFixture();
            var service = new PartyService(remote, new("host", 1, "Host", false), TimeProvider.System,
                _ => { }, _ => Task.CompletedTask);
            var item = new PlaybackSession(1, "movie", "movie", "Fixture") { IsCatalog = true };
            EnableParty(service, item);
            await party!.CreateAsync();
            foreach (var end in new[] { false, true })
            {
                ShowParty(WatchParty, new());
                for (int i = 0; i < 100 && partyPanel?.IsLoaded != true; i++) await Task.Delay(25);
                if (partyPanel?.IsLoaded != true) throw new InvalidOperationException("Watch party did not open.");
                if (!end) DesignGallery.CheckHovers(partyPanel, "Watch party", results);
                partyPanel.StartConfirmation(end);
                partyDialog!.Hide();
                for (int i = 0; i < 100 && partyDialog != null; i++) await Task.Delay(25);
                if (partyDialog != null) throw new InvalidOperationException("Watch party did not close.");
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

            var original = party;
            var suspended = TakeParty() ?? throw new InvalidOperationException("Switching sources dropped the party.");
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

        private sealed class HostFixture : IPartyRemote
        {
            private readonly Guid id = Guid.NewGuid();
            private readonly PartyMember[] members = [new(Guid.NewGuid(), "Host"), new(Guid.NewGuid(), "Guest")];
            private PartyMedia? media;
            private PartyPlayback? playback;
            public bool PartiesEnabled => true;
            public bool VoiceEnabled => false;
            public int Changes { get; private set; }
            public Task<long> ClockAsync(CancellationToken ct) => Task.FromResult(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            public Task<PartySnapshot> UpdateRoomAsync(RoomRequest request, CancellationToken ct)
            {
                if (request.Action is RoomAction.End or RoomAction.Remove) throw new InvalidOperationException("Unconfirmed action.");
                if (request.Action == RoomAction.ChangePlayback) Changes++;
                media ??= request.Media!;
                playback = request.Playback ?? playback;
                var room = new PartyRoom(id, "ABC234", members[0].Id, true, media, playback, 6);
                return Task.FromResult(new PartySnapshot(room, members, members[0].Id, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            }

            public Task<PartyPreview> PreviewAsync(string code, CancellationToken ct) => throw new NotSupportedException();
            public Task<PartyMessage[]> MessagesAsync(Guid room, string device, long after, CancellationToken ct) =>
                Task.FromResult(Array.Empty<PartyMessage>());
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

        internal void StartConfirmation(bool end)
        {
            Render();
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
                    throw new InvalidOperationException("Removing a guest should capture the ID and focus Cancel.");
                CancelConfirmation();
                if (!ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), RemoveMember))
                    throw new InvalidOperationException("Cancel did not return focus to Remove.");
                Remove(RemoveMember, new());
                UpdateGuests([other]);
                if (confirm != null || Guests.SelectedIndex != -1 || RemoveMember.IsEnabled)
                    throw new InvalidOperationException("Another guest was targeted after a departure.");
                UpdateGuests([]);
                Render();
                Chat.Text = string.Join("\n", Enumerable.Range(1, 50));
                ChatScroll.UpdateLayout();
                ChatScroll.ChangeView(null, 0, null, disableAnimation: true);
                UpdateChat(Chat.Text + "\n51");
                if (Unread.Visibility != Visibility.Visible || ChatScroll.VerticalOffset != 0)
                    throw new InvalidOperationException("Chat moved while reading old messages.");
                ShowLatest(Unread, new());
                if (Unread.Visibility == Visibility.Visible) throw new InvalidOperationException("Unread marker stayed visible.");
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
