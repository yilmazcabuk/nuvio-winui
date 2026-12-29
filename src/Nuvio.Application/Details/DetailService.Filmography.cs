using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;

namespace Nuvio.Application.Details;

// The role belongs to this person's credit, never to the catalog or playback identity.
public sealed record FilmographyCredit(LibraryTitle Title, string? Character = null, long? WikipediaPageId = null);
public sealed record Filmography(FilmographyCredit[] Credits, bool FromTmdb = false);

public sealed partial class DetailService
{
    public async Task<DetailResult> WithCharactersAsync(DetailResult origin, CancellationToken ct)
    {
        var data = origin.Data;
        if (filmography == null || origin.PublicCredits != true || origin.Offline || data.Localized) return origin;
        var missing = data.Cast.Take(12).Except(data.Directors, StringComparer.OrdinalIgnoreCase)
            .Except(data.CreditProfiles.Where(p => p.Character != null).Select(p => p.Name), StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (missing.Count == 0) return origin;
        var roles = await filmography.CharactersAsync(data.Title.ContentId, missing, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var matches = roles.People.Where(role => missing.Contains(role.Name) && (role.Character != null || role.ImdbId != null) &&
            !data.CreditProfiles.Any(p => p.Name.Equals(role.Name, StringComparison.OrdinalIgnoreCase) &&
                p.ImdbId != null && role.ImdbId != null && p.ImdbId != role.ImdbId)).ToArray();
        if (matches.Length == 0) return origin;
        var enriched = data.Overlay(new(data.Title, []) { CreditProfiles = matches });
        return origin with
        {
            Data = enriched,
            WikipediaPageId = matches.Any(p => p.Character != null) ? roles.WikipediaPageId : null
        };
    }

    // Look up credits only on demand. Reuse the identity behind the displayed portrait,
    // and never forward a private add-on's names or URLs to a public search service.
    public async Task<Filmography?> FilmographyAsync(DetailResult origin, string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var data = origin.Data;
        if (!data.Directors.Contains(name) && !data.Cast.Contains(name)) return new([]);
        var person = data.CreditProfiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var tmdb = person?.TmdbId;
        if (tmdb is > 0 && TranslationsEnabled)
        {
            var credits = await provider.FilmographyAsync(tmdb.Value, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (credits != null) return new(OtherTitles(data, credits), FromTmdb: true);
        }

        if (filmography == null) return null;
        var imdb = person?.ImdbId;
        if (imdb == null && tmdb == null && origin.PublicCredits == true && !data.Localized && portraits != null)
            imdb = await portraits.PersonIdAsync(name, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        FilmographyCredit[]? titles;
        if (imdb != null) titles = await filmography.FindAsync(imdb, ct).ConfigureAwait(false);
        else if (tmdb is > 0) titles = await filmography.FindByTmdbIdAsync(tmdb.Value, ct).ConfigureAwait(false);
        else return new([]);
        ct.ThrowIfCancellationRequested();
        return titles == null ? null : new(OtherTitles(data, titles));
    }

    private static FilmographyCredit[] OtherTitles(TitleDetails current, FilmographyCredit[] credits)
    {
        // IMDb titles have global IDs. TMDB movies and series have separate ID spaces.
        var imdb = current.Title.ContentId.StartsWith("tt", StringComparison.Ordinal)
            ? current.Title.ContentId : current.ImdbId;
        bool Include(LibraryTitle title) => title.CatalogType() != null && !string.IsNullOrWhiteSpace(title.Name) &&
            title.ContentId != imdb && title.CatalogKey() != current.Title.CatalogKey() &&
            (title.CatalogType() != current.Title.CatalogType() || title.ContentId != $"tmdb:{current.TmdbId}");

        return credits.Where(credit => Include(credit.Title))
            .GroupBy(credit => (credit.Title.ContentId.StartsWith("tt", StringComparison.Ordinal)
                ? null : credit.Title.CatalogType(), credit.Title.ContentId))
            .Select(MergeRoles)
            .OrderByDescending(credit => credit.Title.ReleaseInfo, StringComparer.Ordinal)
            .ThenBy(credit => credit.Title.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private static FilmographyCredit MergeRoles(IEnumerable<FilmographyCredit> group)
    {
        // Cast and crew can overlap, and a performer can play several characters in one work.
        var names = group.Select(credit => credit.Character?.Trim()).Where(name => !string.IsNullOrEmpty(name))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var characters = string.Join(" / ", names);
        return new(group.First().Title, characters.Length == 0 ? null : characters,
            group.FirstOrDefault(credit => credit.WikipediaPageId != null)?.WikipediaPageId);
    }

    // Resolve only the selected title for IMDb-based providers. The grid itself needs no per-title requests.
    public async Task<LibraryTitle> FilmographyTitleAsync(LibraryTitle origin, LibraryTitle selected, CancellationToken ct)
    {
        if (!TranslationsEnabled || !selected.ContentId.StartsWith("tmdb:", StringComparison.Ordinal) ||
            !origin.ContentId.StartsWith("tt", StringComparison.Ordinal)) return selected;
        var imdb = await provider.ExternalImdbIdAsync(selected, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return imdb == null ? selected : selected with { ContentId = imdb };
    }
}
