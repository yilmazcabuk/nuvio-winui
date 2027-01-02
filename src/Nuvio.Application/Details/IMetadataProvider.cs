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
    Task<FilmographyCredit[]?> FilmographyAsync(int personId, CancellationToken ct);
    Task<string?> ExternalImdbIdAsync(LibraryTitle title, CancellationToken ct);
}

public interface ICreditPortraits
{
    bool Supports(string manifest, string id);
    Task<string?> FindAsync(string name, string? imdbId, CancellationToken ct);
    Task<string?> PersonIdAsync(string name, CancellationToken ct);
}

public interface IImdbRatings
{
    Task<float?> FindAsync(string imdbId, CancellationToken ct);
}

public sealed record Tomatometer(int Percent, string Path, DateOnly? AsOf);

public interface ITomatometerSource
{
    Task<Tomatometer?> FindTomatometerAsync(string imdbTitleId, string type, CancellationToken ct);
}

public sealed record CharacterCredits(CreditProfile[] People, long? WikipediaPageId = null);

public interface IPersonFilmography
{
    Task<CharacterCredits> CharactersAsync(string imdbTitleId, IReadOnlySet<string> requested, CancellationToken ct);
    Task<FilmographyCredit[]?> FindAsync(string imdbPersonId, CancellationToken ct);
    Task<FilmographyCredit[]?> FindByTmdbIdAsync(int tmdbPersonId, CancellationToken ct);
}

public sealed record MetadataKey(string[] Manifests, string Type, string Id, string Locale);

public interface IMetadataStore
{
    Task<T?> ReadAsync<T>(MetadataKey key, string section, CancellationToken ct) where T : class;
    Task WriteAsync<T>(MetadataKey key, string section, T value, CancellationToken ct) where T : class;
}
