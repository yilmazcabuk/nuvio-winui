using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Application.Streams;
using Nuvio.Desktop.Party;
using Nuvio.Desktop.Player;
using Nuvio.Desktop.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Party;
using Nuvio.Domain.Streams;
using Nuvio.Windows.Integration;

namespace Nuvio.Desktop.Home;

internal sealed partial class ProfileBrowser
{
    private async Task CheckInvitationAsync(InvitationFixture fixture, Action<Button> invoke, Action<bool, string> check)
    {
        await profile.Catalog.InstallAsync("https://fixture.invalid/manifest.json");
        check(TryNavigate(AppLink.Parse("nuvio://party/ABC234")!), "A party link opens the active profile's invitation");
        var dialog = await FindPartyDialogAsync();
        var panel = (PartyPanel)dialog.Content;
        check(fixture.Previews == 1 && fixture.Joins == 0 && fixture.StreamId == null,
            "A deep link previews the invitation without reserving a seat or querying streams");
        panel.UpdateLayout();
        var people = (StackPanel)panel.FindName("PreviewPeople");
        check(((TextBlock)panel.FindName("PreviewTitle")).Text == "Northern Lights" &&
            ((TextBlock)panel.FindName("PreviewEpisode")).Text == UiStrings.Current.Format(LabelKey.ComposePlayerEpisodeCodeFull, 1, 2) &&
            ((TextBlock)panel.FindName("PreviewHost")).Text.Contains("Amelia") &&
            ((TextBlock)panel.FindName("Capacity")).Text.Contains("3/6") &&
            people.Visibility == Visibility.Visible && people.Children.Count == 3 && people.ActualHeight > 0,
            "The invitation shows the title, exact episode, host and participants before joining");
        await CaptureAsync(DialogPresentation.Part(dialog, "BackgroundElement")!, "preview");
        invoke((Button)panel.FindName("Watch"));
        for (int i = 0; i < 160 && sources == null; i++) await Task.Delay(25);
        var list = sources ?? throw new InvalidOperationException("The invitation did not open Streams.");
        var message = (TextBlock)list.FindName("Message");
        for (int i = 0; i < 100 && message.Text != UiStrings.Current[LabelKey.PartyEpisodeUnavailable]; i++) await Task.Delay(25);
        check(message.Text == UiStrings.Current[LabelKey.PartyEpisodeUnavailable] &&
            ((Button)list.FindName("ChangeEpisode")).Visibility == Visibility.Collapsed &&
            fixture.StreamId == null && fixture.Joins == 0, "A missing party episode cannot fall back to another episode");
        fixture.HasEpisode = true;
        invoke((Button)list.FindName("Retry"));
        var play = (Button)list.FindName("AutoPlay");
        for (int i = 0; i < 100 && play.Visibility != Visibility.Visible; i++) await Task.Delay(25);
        check(fixture.StreamId == "guest-episode" && fixture.Joins == 0 && !fixture.Opened,
            "Retry resolves the guest's source and waits for explicit playback");
        await CaptureAsync(list, "sources");
        invoke(play);
        for (int i = 0; i < 100 && CurrentPage is not PlayerView; i++) await Task.Delay(25);
        check(fixture.Opened && fixture.Media.Snapshot.IsPaused && fixture.Joins == 0 &&
            CurrentPage is PlayerView { PendingPartyPreview: not null } && list.Invitation == null,
            "Only the selected player owns the invitation while it opens paused");
        fixture.Media.Snapshot = fixture.Media.Snapshot with { IsReady = true };
        for (int i = 0; i < 100 && fixture.Joins == 0; i++) await Task.Delay(25);
        check(fixture.Previews == 2 && fixture.Joins == 1 && fixture.Media.Snapshot.Position.TotalSeconds == 42,
            "The ready player verifies the invitation once more and seeks to the host");
        ReturnFromPlayback();
        for (int i = 0; i < 100 && (busy || CurrentPage != list); i++) await Task.Delay(25);
        check(CurrentPage == list && list.Invitation == null && fixture.Leaves == 1,
            "Returning to Streams releases the party seat and clears the invitation");
        ShowFeed();
        await profile.Catalog.DisconnectAsync();

        OpenParty();
        dialog = await FindPartyDialogAsync();
        panel = (PartyPanel)dialog.Content;
        ((TextBox)panel.FindName("Code")).Text = "nuvio://party/ABC234";
        invoke((Button)panel.FindName("PreviewButton"));
        for (int i = 0; i < 100 && fixture.Previews < 3; i++) await Task.Delay(25);
        check(fixture.Previews == 3 && fixture.Joins == 1 && ((StackPanel)panel.FindName("Preview")).Visibility == Visibility.Visible,
            "A pasted invitation link opens the preview without joining automatically");
        invoke((Button)panel.FindName("Companion"));
        for (int i = 0; i < 100 && fixture.Joins < 2; i++) await Task.Delay(25);
        check(fixture.Joins == 2 && fixture.Previews == 4 && playback == null && CurrentPage == null &&
            ((Grid)panel.FindName("Active")).Visibility == Visibility.Visible,
            "Join without video works without an installed stream provider or an active player");
        await CaptureAsync(DialogPresentation.Part(dialog, "BackgroundElement")!, "companion");
        dialog.Hide();
        await home.DialogClosed.WaitAsync(TimeSpan.FromSeconds(5));
        for (int i = 0; i < 100 && busy; i++) await Task.Delay(25);
        check(fixture.Leaves == 2 && !busy, "Closing the companion releases its seat");

        await profile.Catalog.InstallAsync("https://fixture.invalid/manifest.json");
        await CheckContinuousEpisodesAsync(fixture, invoke, check);
        await profile.Catalog.DisconnectAsync();

        async Task<ContentDialog> FindPartyDialogAsync()
        {
            for (int i = 0; i < 100; i++)
            {
                await Task.Delay(25);
                var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(screen.XamlRoot).Select(p => p.Child)
                    .OfType<ContentDialog>().FirstOrDefault(d => d.Content is PartyPanel { IsLoaded: true });
                if (popup != null) return popup;
            }
            throw new InvalidOperationException("No party dialog opened.");
        }

        static async Task CaptureAsync(FrameworkElement view, string name)
        {
            if (Environment.GetEnvironmentVariable("NUVIO_CAPTURE_PARTY") != "1") return;
            await Task.Delay(400);
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(view, (int)view.ActualWidth, (int)view.ActualHeight);
            await Integration.UpdatesDialog.SaveImage(bitmap,
                Path.Combine(AppContext.BaseDirectory, $"party-{UiStrings.Current.Locale}-{name}.png"));
        }
    }

    private async Task CheckContinuousEpisodesAsync(InvitationFixture fixture, Action<Button> invoke, Action<bool, string> check)
    {
        var invitation = await fixture.PreviewAsync("ABC234", default);
        Inspect(invitation.Media!.CatalogEntry(), invitation: invitation with { Code = "ABC234" });
        await UntilAsync(() => sources?.FindName("AutoPlay") is Button { Visibility: Visibility.Visible });
        invoke((Button)sources!.FindName("AutoPlay"));
        await UntilAsync(() => CurrentPage is PlayerView);
        fixture.Ready();
        await UntilAsync(() => CurrentPage is PlayerView { CurrentParty.Connected: true });
        var initial = (PlayerView)CurrentPage!;
        var session = initial.CurrentParty!;
        var panel = ((Border)initial.FindName("PartyContent")).Child;
        var originalSeat = session.Snapshot!.MemberId;
        var play = (Button)initial.FindName("PlayPause");
        var seek = (Slider)initial.FindName("SeekSlider");
        var mute = (Button)initial.FindName("Mute");
        var jumps = new[] { "Rewind", "Forward", "Chapters" }.Select(name => (Button)initial.FindName(name)).ToArray();
        await UntilAsync(() => !play.IsEnabled && seek.Value == 42 && !busy);
        check(!seek.IsEnabled && jumps.All(button => !button.IsEnabled) && mute.IsEnabled &&
            AutomationProperties.GetHelpText(play) == UiStrings.Current[LabelKey.PartyHostOnlyNote],
            "A guest in a host-only room has disabled transport with an explanation and keeps local audio control");
        fixture.Media.SetVolume(26);
        invoke(mute);
        await UntilAsync(() => fixture.Media.Snapshot.Volume == 0);
        check(fixture.Media.Snapshot.Volume == 0 && initial.LastAudibleVolume == 26,
            "Host-only playback still lets a guest mute local audio");
        var seeks = fixture.Media.Seeks;
        // Simulate a queued slider change delivered after permission was revoked.
        seek.Value = 73;
        await UntilAsync(() => seek.Value == 42);
        var track = (Grid)initial.FindName("SeekTrack");
        var played = (Border)initial.FindName("Played");
        check(fixture.Media.Snapshot.IsPaused && fixture.Media.Seeks == seeks && fixture.PlaybackWrites == 0 &&
            Math.Abs(played.Width - track.ActualWidth * .42) < 1,
            "A denied paused seek restores the confirmed thumb and fill without seeking or sending a room command");

        fixture.Host = true;
        await session.RefreshAsync();
        await UntilAsync(() => play.IsEnabled && seek.IsEnabled);
        check(jumps.All(button => button.IsEnabled) && session.CanControl,
            "Promotion enables transport even when the paused media has not changed");
        fixture.Offline = true;
        try { await session.RefreshAsync(); }
        catch (PartyException) when (!session.Connected) { }
        await UntilAsync(() => !play.IsEnabled && !seek.IsEnabled);
        check(!session.CanControl && mute.IsEnabled && session.Snapshot?.MemberId == originalSeat,
            "Losing contact disables even the host's transport and keeps the seat and local mute");
        fixture.Offline = false;
        await session.RefreshAsync();
        await UntilAsync(() => play.IsEnabled && seek.IsEnabled);
        check(session.CanControl && fixture.Media.Snapshot.Volume == 0,
            "Reconnecting restores the host's controls without unmuting");
        seek.Value = 91;
        fixture.Host = false;
        await session.RefreshAsync();
        await UntilAsync(() => !play.IsEnabled && !seek.IsEnabled && seek.Value == 42);
        check(fixture.Media.Seeks == seeks && fixture.PlaybackWrites == 0 && session.Snapshot?.MemberId == originalSeat,
            "Transferring host cancels a pending scrub and restores the room position without a stale command");
        fixture.Finish();
        await UntilAsync(() => ((TextBlock)initial.FindName("LoadingLabel")).Text == UiStrings.Current[LabelKey.PartyWaitHost]);
        check(CurrentPage == initial && !((Button)initial.FindName("Next")).IsEnabled && fixture.Leaves == 2,
            "A guest finishing early waits for the host without leaving or selecting the room's next episode");

        fixture.MoveTo(3);
        await session.RefreshAsync();
        await UntilAsync(() => sources?.RoomEpisode?.Episode == 3 && fixture.StreamId == "guest-3");
        var third = sources!;
        check(suspendedParty?.Session == session && suspendedParty.Panel == panel && playback == null &&
            ((Button)third.FindName("ChangeEpisode")).Visibility == Visibility.Collapsed && session.NeedsEpisodeSource,
            "A host advance opens a local, episode-locked source picker and retains the guest's seat and chat");
        fixture.MoveTo(4);
        await session.RefreshAsync();
        await UntilAsync(() => sources?.RoomEpisode?.Episode == 4 && fixture.StreamId == "guest-4" &&
            sources.FindName("AutoPlay") is Button { Visibility: Visibility.Visible });
        check(sources != third && third.RoomEpisode == null && session.Snapshot!.MemberId == originalSeat,
            "A newer room episode supersedes an unfinished source selection");
        var rejected = sources;
        fixture.FailOpening = true;
        invoke((Button)sources!.FindName("AutoPlay"));
        await UntilAsync(() => sources != rejected && sources?.RoomEpisode?.Episode == 4 &&
            sources.FindName("AutoPlay") is Button { Visibility: Visibility.Visible });
        check(((InfoBar)sources!.FindName("DownloadNotice")).IsOpen && suspendedParty?.Session == session &&
            playback == null && fixture.Leaves == 2, "An early decoder failure keeps the seat and offers another local source");
        invoke((Button)sources!.FindName("AutoPlay"));
        await UntilAsync(() => CurrentPage is PlayerView);
        var fourth = (PlayerView)CurrentPage!;
        fixture.Ready();
        check(fourth.CurrentParty == session && session.Media?.Episode == 4 && !session.NeedsEpisodeSource &&
            fixture.Media.Snapshot.IsPaused && fixture.Media.Snapshot.Position == TimeSpan.Zero &&
            ((Border)fourth.FindName("PartyContent")).Child == panel && fixture.Joins == 3 && fixture.Leaves == 2,
            "The guest's selected source opens paused at zero without another join or another seat");
        check(fixture.Media.Snapshot.Volume == 0 && fourth.LastAudibleVolume == 26,
            "A guest keeps mute and the prior audio level through superseded episodes and a failed source");

        fixture.Host = true;
        await session.RefreshAsync();
        fixture.Finish();
        var rows = (StackPanel)fourth.FindName("PanelRows");
        Button? NextAction() => rows.Children.OfType<Button>().FirstOrDefault(button =>
            AutomationProperties.GetName(button) == UiStrings.Current[LabelKey.WindowsPlayNextEpisode]);
        await UntilAsync(() => NextAction()?.IsEnabled == true && fixture.StreamId == "guest-5");
        check(session.Snapshot!.IsHost && fixture.Advances == 0,
            "A promoted host can choose the next source at EOF before changing the room");
        invoke(NextAction()!);
        await UntilAsync(() => CurrentPage is PlayerView active && active != fourth);
        fixture.Ready();
        check(CurrentPage is PlayerView fifth && fifth.CurrentParty == session &&
            session.Snapshot is { IsHost: true, Party.Media.Episode: 5, Party.Playback.Waiting: true } &&
            fixture.Advances == 1 && fixture.Joins == 3 && fixture.Leaves == 2 && fixture.Media.Snapshot.IsPaused,
            "The host advances the room once, retaining playback authority and waiting for other viewers");

        fixture.Host = false;
        fixture.MoveTo(6);
        await session.RefreshAsync();
        await UntilAsync(() => sources?.RoomEpisode?.Episode == 6 && !busy);
        sources!.GoBack();
        await UntilAsync(() => fixture.Leaves == 3);
        check(suspendedParty == null && playback == null && CurrentPage is Details.DetailsView,
            "Backing out of the new episode leaves the room and returns to Details");
        ShowFeed();

        // Playback from Downloads supplies a catalog session but no stream menu or Details page.
        ShowDownloads();
        fixture.MoveTo(2);
        var direct = profile.Library.CatalogPlayback(invitation.Media!.CatalogEntry().Title,
            new("Download", "", "https://guest.invalid/video"), new("guest-episode", 1, 2, "Second"));
        await PlayAsync(direct, invitation: invitation with { Code = "ABC234" });
        fixture.Ready();
        await UntilAsync(() => CurrentPage is PlayerView { CurrentParty.Connected: true });
        var downloaded = ((PlayerView)CurrentPage!).CurrentParty!;
        fixture.MoveTo(3);
        await downloaded.RefreshAsync();
        await UntilAsync(() => sources is { RoomEpisode.Episode: 3, SelectedEpisode.VideoId: "guest-3" } &&
            sources.FindName("AutoPlay") is Button { Visibility: Visibility.Visible } && !busy);
        check(suspendedParty?.Session == downloaded && playback == null && fixture.Leaves == 3,
            "A guest joining from a downloaded catalog episode follows the host without a prior Details page");
        sources!.GoBack();
        await UntilAsync(() => fixture.Leaves == 4);
        check(CurrentPage is Details.DetailsView && suspendedParty == null,
            "Leaving a downloaded episode's source picker releases its seat and returns to Details");
        ShowFeed();

        // Exercise the full solo route. Changing provider briefly returns to Streams and
        // the durable history already treats 92% as watched with no resume position.
        fixture.MoveTo(2);
        Inspect(invitation.Media!.CatalogEntry(), selected: new("guest-episode", 1, 2, "Second"));
        await UntilAsync(() => !busy && sources?.FindName("AutoPlay") is Button { Visibility: Visibility.Visible });
        var originalSources = sources!;
        invoke((Button)originalSources.FindName("AutoPlay"));
        await UntilAsync(() => !busy && CurrentPage is PlayerView);
        var solo = (PlayerView)CurrentPage!;
        var at = TimeSpan.FromSeconds(138);
        fixture.Media.Snapshot = fixture.Media.Snapshot with
        {
            IsReady = true, IsPaused = true, Position = at, Duration = TimeSpan.FromSeconds(150), Volume = 26
        };
        await UntilAsync(() => ((Slider)solo.FindName("SeekSlider")).Value == 138);
        invoke((Button)solo.FindName("Mute"));
        await UntilAsync(() => fixture.Media.Snapshot.Volume == 0);
        var options = (StackPanel)solo.FindName("PanelRows");
        Button? ActionRow(LabelKey key) => options.Children.OfType<Button>().FirstOrDefault(button =>
            AutomationProperties.GetName(button) == UiStrings.Current[key]);
        invoke((Button)solo.FindName("PlayerSettings"));
        await UntilAsync(() => ActionRow(LabelKey.ComposePlayerSources) != null);
        var light = options.Children.OfType<ToggleSwitch>().Single(toggle =>
            AutomationProperties.GetName(toggle) == UiStrings.Current[LabelKey.AmbientMode]);
        light.IsOn = !light.IsOn;
        var overrideValue = light.IsOn;
        invoke(ActionRow(LabelKey.ComposePlayerSources)!);
        await UntilAsync(() => ActionRow(LabelKey.WindowsAnotherProvider) != null);
        invoke(ActionRow(LabelKey.WindowsAnotherProvider)!);
        ProviderDialog? Provider() => VisualTreeHelper.GetOpenPopupsForXamlRoot(screen.XamlRoot)
            .Select(popup => popup.Child).OfType<ProviderDialog>().FirstOrDefault(dialog => dialog.IsLoaded);
        await UntilAsync(() => Provider() != null);
        invoke((Button)Provider()!.FindName("Refresh"));
        await UntilAsync(() => !busy && sources != originalSources && CurrentPage == sources &&
            sources?.FindName("AutoPlay") is Button { Visibility: Visibility.Visible });
        fixture.ExpectedStart = at;
        invoke((Button)sources!.FindName("AutoPlay"));
        await UntilAsync(() => !busy && CurrentPage is PlayerView);
        fixture.Ready();
        check(CurrentPage is PlayerView { AmbientOverride: { } restoredLight } && restoredLight == overrideValue,
            "Switching providers preserves the ambient override for the same episode");
        check(CurrentPage is PlayerView replacement && replacement != solo && replacement.LastAudibleVolume == 26 &&
            fixture.Media.Snapshot is { IsPaused: true, Volume: 0 } restored && restored.Position == at,
            "Another provider restores a paused, muted solo source at 92% through the full Streams picker");
        ReturnFromPlayback();
        await UntilAsync(() => !busy && CurrentPage == sources);
        ShowFeed();

        static async Task UntilAsync(Func<bool> ready, [System.Runtime.CompilerServices.CallerArgumentExpression("ready")] string? expression = null)
        {
            for (int i = 0; i < 160 && !ready(); ++i) await Task.Delay(25);
            if (!ready()) throw new InvalidOperationException("Episode flow timed out awaiting " + expression);
        }
    }

    private sealed class InvitationFixture : IPartyRemote, IStreamProvider, IProfileCatalogStore, IVideoPlayerFactory
    {
        private readonly PartyMember host = new(Guid.NewGuid(), "Amelia", AvatarColor: "#8B5674");
        private readonly PartyMember first = new(Guid.NewGuid(), "Leo", AvatarColor: "#425BA1");
        private readonly PartyMember second = new(Guid.NewGuid(), "Selin", AvatarColor: "#39746D");
        private readonly PartyMember guest = new(Guid.NewGuid(), "Guest");
        private PartyMedia title = new("series", "fixture-show", "series", "Northern Lights · S01E02", 1, 2);
        private readonly Guid room = Guid.NewGuid();
        public int Previews, Joins, Leaves, Advances, PlaybackWrites;
        public bool Opened, HasEpisode, Host, FailOpening, Offline;
        public TimeSpan ExpectedStart;
        public string? StreamId;
        public MediaFixture Media { get; } = new();
        public bool PartiesEnabled => true;
        public bool VoiceEnabled => false;

        public void Ready() => Media.Snapshot = Media.Snapshot with { IsReady = true };
        public void Finish() => Media.Snapshot = Media.Snapshot with { IsEnded = true, Position = Media.Snapshot.Duration };
        public void MoveTo(int number) => title = title with { Episode = number, Title = $"Northern Lights · S01E{number:00}" };

        public IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage)
        {
            if (source != "https://guest.invalid/video" || start != ExpectedStart)
                throw new InvalidOperationException($"Expected start {ExpectedStart}, received {start}.");
            if (FailOpening)
            {
                FailOpening = false;
                throw new IOException("Fixture decoder failed before player attachment.");
            }
            Opened = true;
            Media.Snapshot = Media.Snapshot with
            {
                Position = start, IsReady = false, IsPaused = false, IsEnded = false, Volume = 100
            };
            return Media;
        }

        public Task<PartyPreview> PreviewAsync(string code, CancellationToken ct)
        {
            if (code != "ABC234") throw new InvalidOperationException("Unexpected invitation code.");
            Previews++;
            return Task.FromResult(new PartyPreview(title, host, 3, 6, Participants: [host, first, second]));
        }

        public Task<PartySnapshot> UpdateRoomAsync(RoomRequest request, CancellationToken ct)
        {
            if (Offline && request.Action == RoomAction.Heartbeat) throw new AccountException("Simulated disconnect");
            if (request.Action == RoomAction.ChangePlayback) PlaybackWrites++;
            if (request.Action == RoomAction.Join) Joins++;
            if (request.Action == RoomAction.Leave) Leaves++;
            if (request.Action == RoomAction.AdvanceEpisode)
            {
                if (!Host || request.Playback is not { Waiting: true, Paused: true, PositionMs: 0 } ||
                    request.Media?.Episode != title.Episode + 1)
                    throw new InvalidOperationException("Invalid host advance.");
                title = request.Media!;
                Advances++;
            }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var leader = Host ? guest.Id : host.Id;
            var wait = title.Episode != 2;
            var party = new PartyRoom(room, "ABC234", leader, true, title,
                new(title.Episode!.Value, true, wait ? 0 : 42_000, now, leader, title.Key, Waiting: wait), 6);
            return Task.FromResult(new PartySnapshot(party, [host, first, second, guest], guest.Id, now));
        }

        public Task<long> ClockAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<PartyMessage[]> MessagesAsync(Guid id, string device, long after, CancellationToken ct) =>
            Task.FromResult(Array.Empty<PartyMessage>());
        public Task<PartyMessage> SendMessageAsync(Guid id, string device, string text, Guid clientId, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) => Task.FromResult<SavedCatalog?>(null);
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => Task.CompletedTask;
        public string ValidateProvider(string url) => url;
        public Task<IReadOnlyList<AddonCatalog>> CatalogsAsync(string manifest, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AddonCatalog>>([]);
        public Task<IReadOnlyList<LibraryTitle>> ReadCatalogAsync(string manifest, AddonCatalog catalog, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<Episode>> EpisodesAsync(string manifest, string seriesId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Episode>>(HasEpisode && seriesId == title.MetaId
                ? (Episode[])[new("guest-episode", 1, 2, "Second"), new("guest-3", 1, 3, "Third"),
                    new("guest-4", 1, 4, "Fourth"), new("guest-5", 1, 5, "Fifth"), new("guest-6", 1, 6, "Sixth")]
                : (Episode[])[new("wrong-episode", 1, 1, "First")]);
        public Task<IReadOnlyList<StreamOption>> StreamsAsync(string manifest, string type, string videoId, CancellationToken ct)
        {
            StreamId = videoId;
            return Task.FromResult<IReadOnlyList<StreamOption>>((StreamOption[])[new("Guest provider", "", "https://guest.invalid/video")]);
        }
    }
}
