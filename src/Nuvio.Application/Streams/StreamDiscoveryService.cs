using Nuvio.Application.Catalog;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Streams;

public sealed class StreamDiscoveryService(IStreamProvider provider)
{
    public CatalogPages? Pages { get; } = provider is ICatalogPages source ? new CatalogPages(source) : null;
    internal Task<AddonManifest> DescribeAsync(string manifest, CancellationToken ct) =>
        provider.ManifestAsync(manifest, true, ct);

    public async Task<SubtitleCapabilities> SubtitleCapabilitiesAsync(string manifest, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var description = await DescribeAsync(ValidateProvider(manifest), ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return description.Subtitles;
    }

    public string ValidateProvider(string url) => provider.ValidateProvider(url);

    public async Task<IReadOnlyList<LibraryTitle>> CatalogAsync(
        string addonUrl, CancellationToken ct = default, IReadOnlyList<LibraryTitle>? cached = null) =>
        (await SnapshotAsync(addonUrl, ct, cached).ConfigureAwait(false)).Titles;

    internal async Task<(AddonManifest Description, IReadOnlyList<LibraryTitle> Titles)> SnapshotAsync(
        string addonUrl, CancellationToken ct, IReadOnlyList<LibraryTitle>? cached)
    {
        ct.ThrowIfCancellationRequested();
        var manifest = ValidateProvider(addonUrl);
        var description = await provider.ManifestAsync(manifest, false, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var requests = description.Catalogs.Where(c => !c.RequiresExtras)
            .Select(c => LibraryTitle.NormalizeCatalogType(c.Type) is { } type ? c with { Type = type } : null)
            .OfType<AddonCatalog>()
            .DistinctBy(c => c.Type)
            .Select(LoadAsync);
        var pages = await Task.WhenAll(requests).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (pages.Length > 0 && pages.All(page => page.Titles is null))
            throw new StreamDiscoveryException("The add-on could not load its catalogs.");

        // Keep manifest order. Only failed pages fall back to cache. An empty page replaces stale titles.
        return (description, pages.SelectMany(page => page.Titles ?? cached?.Where(item => item.CatalogType() == page.Type) ?? [])
            .Where(item => item.CatalogType() != null)
            .DistinctBy(item => item.CatalogKey()).ToArray());

        async Task<(string Type, IReadOnlyList<LibraryTitle>? Titles)> LoadAsync(AddonCatalog catalog)
        {
            try
            {
                var titles = Pages == null
                    ? await provider.ReadCatalogAsync(manifest, catalog, ct).ConfigureAwait(false)
                    : (await Pages.LoadAsync(new(manifest, catalog), ct).ConfigureAwait(false)).Titles;
                return (catalog.Type, titles);
            }
            catch (StreamDiscoveryException) { return (catalog.Type, null); }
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
