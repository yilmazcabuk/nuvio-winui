using Nuvio.Application.Playback;
using Nuvio.Application.Party;
using Nuvio.Application.Streams;
using Nuvio.Desktop.Details;
using Nuvio.Desktop.Player;
using Nuvio.Desktop.Streams;
using Nuvio.Domain.Party;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Home;

internal sealed partial class ProfileBrowser
{
    private sealed record PlayerContext(DetailsView Details, PlaybackSources Sources);
    private SuspendedParty? suspendedParty;
    // Only live while a replacement source is being chosen, including room episode changes.
    private PlaybackTransition? pendingReplacement;

    private void SuspendParty(PlayerView player)
    {
        suspendedParty = player.TakeParty();
        if (suspendedParty != null) suspendedParty.Panel.StatusChanged += OnSuspendedPartyStatus;
    }

    private SuspendedParty? TakeSuspendedParty()
    {
        var seat = suspendedParty;
        suspendedParty = null;
        if (seat != null) seat.Panel.StatusChanged -= OnSuspendedPartyStatus;
        return seat;
    }

    private void DiscardSuspendedParty()
    {
        pendingReplacement = null;
        if (TakeSuspendedParty() is not { } seat) return;
        sources?.ReleaseRoomEpisode(ended: seat.Session.Snapshot == null);
        seat.Panel.Detach();
    }

    private void OnSuspendedPartyStatus()
    {
        if (suspendedParty?.Session.Snapshot == null) QueueEpisodeChange();
    }

    private void QueueEpisodeChange() => screen.DispatcherQueue.TryEnqueue(FollowPartyEpisode);

    // A heartbeat can move the room again during provider selection or while opening a
    // source. Read the authoritative target here, including after each navigation command.
    private void FollowPartyEpisode()
    {
        if (cancelled || busy) return;
        if (suspendedParty is { Session.Snapshot: null })
        {
            DiscardSuspendedParty();
            if (CurrentPage is PlayerView && playback == null) GoBack();
            return;
        }
        var player = CurrentPage as PlayerView;
        var session = suspendedParty?.Session ?? player?.CurrentParty;
        if (session is not { NeedsEpisodeSource: true, Snapshot.Party.Media: { } media } ||
            CurrentPage is StreamsView list && list.RoomEpisode?.Key == media.Key) return;

        RunAsync(async () =>
        {
            if (player != null)
            {
                pendingReplacement = playback?.CaptureTransition() ?? pendingReplacement;
                if (suspendedParty == null) SuspendParty(player);
                await ClosePlayerAsync();
                if (cancelled) return;
                RemoveSources(keepParty: true);
            }
            if (suspendedParty?.Session.Snapshot?.Party?.Media is not { } target) return;
            // A downloaded catalog episode can join directly, without a Details page.
            // Build its normal return path before opening the next episode's source list.
            var details = pages.Children.SkipLast(1).LastOrDefault() as DetailsView;
            if (details?.Entry.Title.ContentId != target.MetaId)
            {
                var entry = target.CatalogEntry();
                details = CreateDetails(model.Find(entry) ?? entry);
                ShowOverlay(details, keepParty: true);
            }
            ShowSources(details, selected: null, changeProvider: false);
        });
    }

    private async Task ReplaceSourceAsync(PlaybackRequest request, StreamPlan? plan, PlayerContext? context, bool next = false)
    {
        request = request.Continuing(playback?.CaptureTransition());
        PartyPreview? invitation = null;
        if (CurrentPage is PlayerView player)
        {
            if (!next) invitation = player.PendingPartyPreview;
            SuspendParty(player);
        }
        // Finish the outgoing checkpoint before opening another source for the same episode.
        await ClosePlayerAsync(switching: true);
        if (cancelled) return;
        if (next) RemoveSources(keepParty: true);
        await PlayAsync(request, plan, context: context, switching: true, invitation: invitation);
    }

    private void AttachSources(PlaybackHost host, PlayerContext context)
    {
        var (details, menu) = context;
        host.CanChangeSource = true;
        host.CanPlayNext = menu.Next != null;
        host.Guide = details.LoadedTitle?.Certification;
        host.LoadStreamsAsync = menu.LoadAsync;
        host.PlayStream = (next, plan) => RunAsync(() => SwitchAsync(next, plan));
        host.ChangeSource += () => RunAsync(async () =>
        {
            if (playback != host || !await ConfigureAsync(forPlayback: true) || cancelled) return;
            var player = CurrentPage as PlayerView;
            var invitation = player?.PendingPartyPreview;
            pendingReplacement = host.CaptureTransition();
            if (player != null) SuspendParty(player);
            await ClosePlayerAsync();
            if (cancelled) return;
            GoBack();
            await FindSourcesAsync(details, true, menu.Current, configured: true, invitation: invitation);
            if (CurrentPage is not StreamsView) DiscardSuspendedParty();
        });

        async Task SwitchAsync(bool next, StreamPlan plan)
        {
            if (playback != host || CurrentPage is not PlayerView player ||
                next && (menu.Next == null || player.PendingPartyPreview != null)) return;
            var target = next ? menu.Advance(profile.Details.Now) : menu;
            var request = profile.Library.CatalogPlayback(details.Entry.Title, plan.Current, target.Current, profile.Catalog.Current);
            if (next && player.CurrentParty is { Snapshot: not null } party)
            {
                if (PartyMedia.From(request.Session) is not { } media || party.NeedsEpisodeSource) return;
                try { await party.AdvanceEpisodeAsync(media); }
                catch (PartyException error) { player.NotifyPartyFailure(error.Message); return; }
                if (cancelled || playback != host || party.Snapshot?.Party?.Media.Key != media.Key) return;
            }
            await ReplaceSourceAsync(request, plan, new(details, target), next);
        }
    }
}
