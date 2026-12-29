using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;

namespace Nuvio.Application.Details;

public interface IMetadataProvider
{
    // Empty when enrichment is disabled. Include the region to isolate localized cache entries.
    string Locale { get; }
    Task<TitleDetails?> FetchAsync(string manifest, LibraryTitle title, CancellationToken ct);
    Task<TitleDetails?> TranslateAsync(TitleDetails details, CancellationToken ct);
    Task<EpisodeDetails[]?> TranslateSeasonAsync(int tmdbId, int season, CancellationToken ct);
}

public interface ICreditPortraits
{
    bool Supports(string manifest, string id);
    Task<string?> FindAsync(string name, CancellationToken ct);
}

public sealed record MetadataKey(string[] Manifests, string Type, string Id, string Locale);

public interface IMetadataStore
{
    Task<T?> ReadAsync<T>(MetadataKey key, string section, CancellationToken ct) where T : class;
    Task WriteAsync<T>(MetadataKey key, string section, T value, CancellationToken ct) where T : class;
}
