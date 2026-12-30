using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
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

    private sealed class InvitationFixture : IPartyRemote, IStreamProvider, IProfileCatalogStore, IVideoPlayerFactory
    {
        private readonly PartyMember host = new(Guid.NewGuid(), "Amelia", AvatarColor: "#8B5674");
        private readonly PartyMember first = new(Guid.NewGuid(), "Leo", AvatarColor: "#425BA1");
        private readonly PartyMember second = new(Guid.NewGuid(), "Selin", AvatarColor: "#39746D");
        private readonly PartyMember guest = new(Guid.NewGuid(), "Guest");
        private readonly PartyMedia title = new("series", "fixture-show", "series", "Northern Lights · S01E02", 1, 2);
        private readonly Guid room = Guid.NewGuid();
        public int Previews, Joins, Leaves;
        public bool Opened, HasEpisode;
        public string? StreamId;
        public MediaFixture Media { get; } = new();
        public bool PartiesEnabled => true;
        public bool VoiceEnabled => false;

        public IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage)
        {
            if (source != "https://guest.invalid/video" || start != TimeSpan.Zero) throw new InvalidOperationException();
            Opened = true;
            Media.Snapshot = Media.Snapshot with { Position = start, IsReady = false };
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
            if (request.Action == RoomAction.Join) Joins++;
            if (request.Action == RoomAction.Leave) Leaves++;
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var party = new PartyRoom(room, "ABC234", host.Id, true, title, new(1, true, 42_000, now, host.Id, title.Key), 6);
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
                ? (Episode[])[new("guest-episode", 1, 2, "Second")] : (Episode[])[new("wrong-episode", 1, 1, "First")]);
        public Task<IReadOnlyList<StreamOption>> StreamsAsync(string manifest, string type, string videoId, CancellationToken ct)
        {
            StreamId = videoId;
            return Task.FromResult<IReadOnlyList<StreamOption>>((StreamOption[])[new("Guest provider", "", "https://guest.invalid/video")]);
        }
    }
}
