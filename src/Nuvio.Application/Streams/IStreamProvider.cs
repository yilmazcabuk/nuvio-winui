using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Streams;

public sealed class StreamDiscoveryException(string message) : Exception(message);

public interface IStreamProvider
{
    string ValidateProvider(string url);
    Task<IReadOnlyList<AddonCatalog>> CatalogsAsync(string manifest, CancellationToken ct);
    Task<IReadOnlyList<AddonCatalog>> DiscoverableCatalogsAsync(string manifest, CancellationToken ct) =>
        CatalogsAsync(manifest, ct);
    Task<IReadOnlyList<LibraryTitle>> ReadCatalogAsync(string manifest, AddonCatalog catalog, CancellationToken ct);
    Task<IReadOnlyList<Episode>> EpisodesAsync(string manifest, string seriesId, CancellationToken ct);
    Task<IReadOnlyList<StreamOption>> StreamsAsync(string manifest, string type, string videoId, CancellationToken ct);
}
