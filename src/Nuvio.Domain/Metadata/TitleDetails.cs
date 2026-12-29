using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Domain.Metadata;

public sealed record EpisodeDetails(Episode Video, string? Overview = null, float? Rating = null)
{
    public bool Upcoming(DateTimeOffset now) => Video.Released > now;
}

public sealed record CreditProfile(string Name, string? Photo = null, string? Character = null)
{
    public override string ToString() => Name;
}

public sealed record TitleDetails(LibraryTitle Title, EpisodeDetails[] Episodes)
{
    public string? ImdbId { get; init; }
    public int? TmdbId { get; init; }
    public bool Localized { get; init; }
    public float? TmdbRating { get; init; }
    public string? OriginalTitle { get; init; }
    public string[] Cast { get; init; } = [];
    public string[] Directors { get; init; } = [];
    public CreditProfile[] CreditProfiles { get; init; } = [];
    public string? Country { get; init; }
    public Trailer? Trailer { get; init; }
    public string? Certification { get; init; }

    // Keep the original name lists readable in saved details. A person can have both roles.
    public TitleDetails WithCredits(IEnumerable<CreditProfile> cast, IEnumerable<CreditProfile> directors)
    {
        static string[] Names(CreditProfile[] rows) => rows.Select(row => row.Name.Trim())
            .Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(24).ToArray();

        var actors = cast.ToArray();
        var crew = directors.ToArray();
        var castNames = Names(actors);
        var directorNames = Names(crew);
        return this with
        {
            Cast = castNames, Directors = directorNames,
            CreditProfiles = MatchProfiles(castNames, directorNames, actors.Concat(crew))
        };
    }

    private static CreditProfile[] MatchProfiles(string[] cast, string[] directors, IEnumerable<CreditProfile> rows)
    {
        var people = rows.Where(row => row != null).ToLookup(row => row.Name.Trim(), StringComparer.OrdinalIgnoreCase);
        if (people.Count == 0) return [];
        return cast.Concat(directors).Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => new CreditProfile(name,
                people[name].Select(row => row.Photo).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)),
                people[name].Select(row => row.Character).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))))
            .Where(row => row.Photo != null || row.Character != null).ToArray();
    }

    // IDs on the originating catalog are authoritative for both playback and history.
    // Enrichment is a display projection. Missing translations and artwork never clear good data.
    public TitleDetails Overlay(TitleDetails other)
    {
        var display = other.Title;
        var cast = other.Cast.Length == 0 ? Cast : other.Cast;
        var directors = other.Directors.Length == 0 ? Directors : other.Directors;
        return this with
        {
            Title = Title with
            {
                Name = string.IsNullOrWhiteSpace(display.Name) ? Title.Name : display.Name,
                Poster = display.Poster ?? Title.Poster,
                Background = display.Background ?? Title.Background,
                Logo = display.Logo ?? Title.Logo,
                Status = display.Status ?? Title.Status,
                ReleaseInfo = display.ReleaseInfo ?? Title.ReleaseInfo,
                Description = display.Description ?? Title.Description,
                Runtime = display.Runtime ?? Title.Runtime,
                Genres = display.Genres.Length == 0 ? Title.Genres : display.Genres,
                ImdbRating = display.ImdbRating ?? Title.ImdbRating,
                OriginalLanguage = display.OriginalLanguage ?? Title.OriginalLanguage
            },
            Episodes = other.Episodes.Length == 0 ? Episodes : other.Episodes,
            ImdbId = other.ImdbId ?? ImdbId, TmdbId = other.TmdbId ?? TmdbId,
            Localized = Localized || other.Localized,
            OriginalTitle = other.OriginalTitle ?? OriginalTitle, TmdbRating = other.TmdbRating ?? TmdbRating,
            Cast = cast, Directors = directors,
            CreditProfiles = MatchProfiles(cast, directors, other.CreditProfiles.Concat(CreditProfiles)),
            Trailer = Trailer ?? other.Trailer,
            Country = other.Country ?? Country, Certification = other.Certification ?? Certification
        };
    }

    public TitleDetails LocalizeEpisodes(IEnumerable<EpisodeDetails> translations)
    {
        var lookup = translations.DistinctBy(e => (e.Video.Season, e.Video.Number))
            .ToDictionary(e => (e.Video.Season, e.Video.Number));
        var episodes = Episodes.Select(row =>
        {
            var video = row.Video;
            if (!lookup.TryGetValue((video.Season, video.Number), out var match)) return row;
            return new EpisodeDetails(video with
            {
                Title = string.IsNullOrWhiteSpace(match.Video.Title) ? video.Title : match.Video.Title,
                Thumbnail = match.Video.Thumbnail ?? video.Thumbnail,
                Released = video.Released ?? match.Video.Released
            }, match.Overview ?? row.Overview, match.Rating ?? row.Rating);
        });
        return this with { Episodes = episodes.ToArray() };
    }
}
