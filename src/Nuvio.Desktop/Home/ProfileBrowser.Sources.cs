using Nuvio.Application.Streams;
using Nuvio.Desktop.Details;
using Nuvio.Desktop.Player;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Home;

internal sealed partial class ProfileBrowser
{
    private sealed record PlayerContext(DetailsView Details, PlaybackSources Sources);

    private void AttachSources(PlaybackHost host, PlayerContext context)
    {
        var (details, menu) = context;
        host.CanChangeSource = true;
        host.CanPlayNext = menu.Next != null;
        host.Guide = details.LoadedTitle?.Certification;
        host.LoadStreamsAsync = menu.LoadAsync;
        host.PlayStream = (next, option) => RunAsync(() => SwitchAsync(next, StreamPlan.Manual(option)));
        host.ChangeSource += () => RunAsync(async () =>
        {
            if (playback != host || !await ConfigureAsync() || cancelled) return;
            await ClosePlayerAsync();
            if (!cancelled) await FindSourcesAsync(details, true, menu.Current, configured: true);
        });
        host.NextEpisode += () => RunAsync(async () =>
        {
            if (playback != host || menu.Next == null) return;
            try
            {
                var choices = await menu.LoadAsync(true, model.Lifetime);
                if (choices.Count > 0)
                {
                    await SwitchAsync(true, StreamPlan.Automatic(choices));
                    return;
                }
            }
            catch (StreamDiscoveryException) { }
            if (!cancelled && overlay.Content is PlayerView player) player.NotifyUnavailable();
        });

        async Task SwitchAsync(bool next, StreamPlan plan)
        {
            if (playback != host || next && menu.Next == null) return;
            var target = next ? menu.Advance(profile.Details.Now) : menu;
            var request = profile.Library.CatalogPlayback(details.Entry.Title, plan.Current, target.Current, profile.Catalog.Current);
            // Finish the outgoing checkpoint before opening another source for the same episode.
            await ClosePlayerAsync(switching: true);
            if (cancelled) return;
            if (next)
            {
                sources?.Cancel();
                sources = null;
            }
            await PlayAsync(request, plan, context: new(details, target), switching: true);
        }
    }
}
