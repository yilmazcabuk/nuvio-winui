using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Streams;

public sealed class StreamDiscoveryService(IStreamProvider provider)
{
    public string ValidateProvider(string url) => provider.ValidateProvider(url);

    public async Task<IReadOnlyList<LibraryTitle>> CatalogAsync(string addonUrl, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var manifest = ValidateProvider(addonUrl);
        var catalogs = await provider.CatalogsAsync(manifest, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var requests = catalogs.Where(c => !c.RequiresExtras)
            .Select(c => LibraryTitle.NormalizeCatalogType(c.Type) is { } type ? c with { Type = type } : null)
            .OfType<AddonCatalog>()
            .DistinctBy(c => c.Type)
            .Select(LoadAsync);
        var pages = await Task.WhenAll(requests).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (pages.Length > 0 && pages.All(page => page is null))
            throw new StreamDiscoveryException("The add-on could not load its catalogs.");

        // Keep manifest order even if the second request finishes first.
        return pages.OfType<IReadOnlyList<LibraryTitle>>().SelectMany(page => page)
            .Where(item => item.CatalogType() != null)
            .DistinctBy(item => item.CatalogKey()).ToArray();

        async Task<IReadOnlyList<LibraryTitle>?> LoadAsync(AddonCatalog catalog)
        {
            try { return await provider.ReadCatalogAsync(manifest, catalog, ct).ConfigureAwait(false); }
            catch (StreamDiscoveryException) { return null; }
        }
    }

    public async Task<IReadOnlyList<Episode>> EpisodesAsync(
        string addonUrl, string seriesId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var episodes = await provider.EpisodesAsync(ValidateProvider(addonUrl), seriesId, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return episodes.DistinctBy(episode => episode.VideoId, StringComparer.Ordinal)
            .OrderBy(episode => episode.Season).ThenBy(episode => episode.Number).ToArray();
    }

    public async Task<IReadOnlyList<StreamOption>> StreamsAsync(
        string addonUrl, string type, string videoId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var kind = LibraryTitle.NormalizeCatalogType(type)
            ?? throw new StreamDiscoveryException("Choose a movie or a series episode.");
        var streams = await provider.StreamsAsync(ValidateProvider(addonUrl), kind, videoId, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return streams.DistinctBy(stream => stream.Url, StringComparer.Ordinal).ToArray();
    }
}
