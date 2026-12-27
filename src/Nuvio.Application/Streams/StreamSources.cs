using Nuvio.Application.Library;
using Nuvio.Application.Plugins;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Streams;

public sealed class StreamSources(ProfileCatalog catalog, ProfilePlugins plugins)
{
    public bool CanSearch(LibraryTitle title, int? tmdb) => catalog.Current != null ||
        ResolveId(title, tmdb) != null && plugins.Repositories.Any(r => r.Scripts.Any(s => s.Enabled));

    public async Task<IReadOnlyList<Episode>> EpisodesAsync(LibraryTitle title, CancellationToken ct)
    {
        var installed = catalog.Installed;
        foreach (var item in Enabled(installed, title))
        {
            try
            {
                var list = await catalog.Streams.EpisodesAsync(item.Manifest, title.ContentId, ct).ConfigureAwait(false);
                if (catalog.Installed == installed && list.Count != 0) return list;
            }
            catch (StreamDiscoveryException) { }
            if (catalog.Installed != installed) throw ProvidersChanged();
        }
        ct.ThrowIfCancellationRequested();
        throw new StreamDiscoveryException("Couldn't find episodes. Check your add-ons or retry.");
    }

    public async Task<IReadOnlyList<StreamOption>> FindAsync(LibraryTitle title, int? tmdb, Episode? episode, CancellationToken ct)
    {
        var installed = catalog.Installed;
        var scripts = plugins.Repositories;
        var providers = Enabled(installed, title).ToArray();
        var calls = providers.Select(item => ReadAsync(async () =>
        {
            var videoId = episode?.VideoId ?? title.ContentId;
            if (episode != null && providers.Length > 1)
            {
                // An episode ID may be opaque to every other provider. Match only by a unique
                // season and episode pair when that provider publishes its own episode list.
                IReadOnlyList<Episode> local;
                try { local = await catalog.Streams.EpisodesAsync(item.Manifest, title.ContentId, ct).ConfigureAwait(false); }
                catch (StreamDiscoveryException) { local = []; } // Stream-only add-ons use the supplied ID.
                if (local.Count != 0)
                {
                    if (episode.ResolveForResume(local) is not { } match) return [];
                    videoId = match.VideoId;
                }
            }
            if (installed != catalog.Installed) throw ProvidersChanged();
            return await catalog.Streams.StreamsAsync(item.Manifest, title.ContentType, videoId, ct).ConfigureAwait(false);
        })).ToList();
        if (ResolveId(title, tmdb) is { } id && scripts.Count > 0)
            calls.Add(ReadAsync(() => plugins.StreamsAsync(new(id, episode == null ? "movie" : "tv",
                episode?.Season, episode?.Number), ct)));
        var results = await Task.WhenAll(calls).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (catalog.Installed != installed || plugins.Repositories != scripts)
            throw ProvidersChanged();
        if (results.All(result => result == null))
            throw new StreamDiscoveryException("Couldn't load streams. Check your providers or retry.");
        return StreamPlan.Rank(results.SelectMany(r => r ?? []));
    }

    private static async Task<IReadOnlyList<StreamOption>?> ReadAsync(Func<Task<IReadOnlyList<StreamOption>>> read)
    {
        try { return await read().ConfigureAwait(false); }
        catch (StreamDiscoveryException) { return null; }
    }

    private static StreamDiscoveryException ProvidersChanged() => new("Your providers changed. Refresh to find streams.");

    private static IEnumerable<SavedCatalog> Enabled(IEnumerable<SavedCatalog> installed, LibraryTitle title) =>
        installed.Where(p => p.Enabled)
        .OrderByDescending(p => p.Titles.Any(t => t.CatalogKey() == title.CatalogKey()));

    private static int? ResolveId(LibraryTitle title, int? tmdb) => tmdb ??
        (title.ContentId.StartsWith("tmdb:", StringComparison.OrdinalIgnoreCase) &&
        int.TryParse(title.ContentId.AsSpan(5), out var id) && id > 0 ? id : null);
}
