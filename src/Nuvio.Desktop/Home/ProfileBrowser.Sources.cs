using Nuvio.Application.Playback;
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

    private void DiscardSuspendedParty()
    {
        suspendedParty?.Panel.Detach();
        suspendedParty = null;
    }

    private async Task ReplaceSourceAsync(PlaybackRequest request, StreamPlan? plan, PlayerContext? context, bool next = false)
    {
        PartyPreview? invitation = null;
        if (!next && CurrentPage is PlayerView player)
        {
            invitation = player.PendingPartyPreview;
            suspendedParty = player.TakeParty();
        }
        // Finish the outgoing checkpoint before opening another source for the same episode.
        await ClosePlayerAsync(switching: true);
        if (cancelled) return;
        if (next) RemoveSources();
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
            suspendedParty = player?.TakeParty();
            await ClosePlayerAsync();
            if (cancelled) return;
            GoBack();
            await FindSourcesAsync(details, true, menu.Current, configured: true, invitation: invitation);
            if (CurrentPage is not StreamsView) DiscardSuspendedParty();
        });

        async Task SwitchAsync(bool next, StreamPlan plan)
        {
            if (playback != host || next && menu.Next == null) return;
            var target = next ? menu.Advance(profile.Details.Now) : menu;
            var request = profile.Library.CatalogPlayback(details.Entry.Title, plan.Current, target.Current, profile.Catalog.Current);
            await ReplaceSourceAsync(request, plan, new(details, target), next);
        }
    }
}
