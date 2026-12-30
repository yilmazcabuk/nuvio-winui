using Nuvio.Application.Library;
using Nuvio.Application.Plugins;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Streams;

public sealed partial class StreamSources(ProfileCatalog catalog, ProfilePlugins plugins, TimeProvider clock,
    Func<LibraryTitle, CancellationToken, Task<int?>>? lookupTmdb = null)
{
    public bool CanSearch(LibraryTitle title, int? tmdb) => catalog.Current != null ||
        ResolveId(title, tmdb) != null && plugins.Repositories.Any(r => r.Scripts.Any(s => s.Enabled));

    public async Task<IReadOnlyList<Episode>> EpisodesAsync(LibraryTitle title, CancellationToken ct,
        Episode? required = null)
    {
        var installed = catalog.Installed;
        foreach (var item in Enabled(installed, title))
        {
            try
            {
                var list = await catalog.Streams.EpisodesAsync(item.Manifest, title.ContentId, ct).ConfigureAwait(false);
                // A party guest needs the host's exact episode. A partial or ambiguous first catalog
                // must not prevent another installed provider from supplying its own unique ID.
                if (catalog.Installed == installed && list.Count != 0 &&
                    (required == null || required.ResolveForResume(list) is { VideoId.Length: > 0 })) return list;
            }
            catch (StreamDiscoveryException) { }
            if (catalog.Installed != installed) throw ProvidersChanged();
        }
        ct.ThrowIfCancellationRequested();
        if (required != null) return [];
        throw new StreamDiscoveryException("Couldn't find episodes. Check your add-ons or retry.");
    }

    private async Task<IReadOnlyList<StreamOption>> QueryAsync(LibraryTitle title, int? tmdb, Episode? episode,
        IReadOnlyList<SavedCatalog> installed, IReadOnlyList<PluginRepository> scripts, CancellationToken ct)
    {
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
        var type = episode == null ? "movie" : "tv";
        if (scripts.Any(r => r.Scripts.Any(s => s.Enabled && s.Types.Contains(type))))
            calls.Add(ReadAsync(async () =>
            {
                // Resume can bypass Details. Resolve the missing ID alongside the direct provider requests.
                var id = ResolveId(title, tmdb);
                if (id == null && lookupTmdb != null) id = await lookupTmdb(title, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (id is not > 0 || installed != catalog.Installed || scripts != plugins.Repositories) return [];
                return await plugins.StreamsAsync(new(id.Value, type, episode?.Season, episode?.Number), ct)
                    .ConfigureAwait(false);
            }));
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
        installed.Where(p => p.Enabled && !p.SubtitleOnly)
        .OrderByDescending(p => p.Titles.Any(t => t.CatalogKey() == title.CatalogKey()));

    private static int? ResolveId(LibraryTitle title, int? tmdb) => tmdb ??
        (title.ContentId.StartsWith("tmdb:", StringComparison.OrdinalIgnoreCase) &&
        int.TryParse(title.ContentId.AsSpan(5), out var id) && id > 0 ? id : null);
}
