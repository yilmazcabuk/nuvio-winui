using System.Globalization;
using System.Text.Json;
using Nuvio.Application.Details;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Streams;

namespace Nuvio.Infrastructure.Metadata;

internal static class TmdbResponse
{
    private static JsonElement Field(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;

    private static IEnumerable<JsonElement> Rows(JsonElement item, string name) =>
        Field(item, name) is { ValueKind: JsonValueKind.Array } rows ? rows.EnumerateArray() : [];

    private static string? RawString(JsonElement item, string name)
    {
        if (Field(item, name) is not { ValueKind: JsonValueKind.String } field) return null;
        try { return field.GetString(); }
        catch (InvalidOperationException) { return null; } // Incomplete Unicode escape in a provider field.
    }

    private static string? Text(JsonElement item, string name) =>
        RawString(item, name)?.Trim() is { Length: > 0 } text && !text.Contains("://") ? text : null;

    private static int? Number(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : null;
    private static float? Rating(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var n) && n is > 0 and <= 10 ? n : null;

    private static string? Image(JsonElement item, string name, string size) =>
        Text(item, name) is { Length: > 1 and < 200 } path && path[0] == '/' && !path.Contains("..") &&
            path.Skip(1).All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
                ? $"https://image.tmdb.org/t/p/{size}{path}" : null;

    private static string[] Names(IEnumerable<JsonElement> rows) =>
        rows.Select(row => Text(row, "name")).OfType<string>().Distinct().Take(24).ToArray();

    private static IEnumerable<CreditProfile> People(IEnumerable<JsonElement> rows)
    {
        foreach (var row in rows.Take(64))
        {
            if (CreditText.Decode(RawString(row, "name")) is not { } name) continue;
            var id = Number(Field(row, "id"));
            yield return new(name, Image(row, "profile_path", "w185"),
                CreditText.Decode(RawString(row, "character")), id > 0 ? id : null);
        }
    }

    internal static FilmographyCredit[]? Filmography(JsonElement root, int personId)
    {
        if (Number(Field(root, "id")) != personId ||
            Field(root, "cast").ValueKind != JsonValueKind.Array && Field(root, "crew").ValueKind != JsonValueKind.Array)
            return null;

        var credits = new List<FilmographyCredit>();
        foreach (var group in new[] { "cast", "crew" })
        foreach (var row in Rows(root, group).Take(1000))
        {
            var id = Number(Field(row, "id"));
            if (id is not > 0) continue;
            var media = Text(row, "media_type");
            if (media is not ("movie" or "tv")) continue;
            var series = media == "tv";
            var name = Text(row, series ? "name" : "title") ?? Text(row, series ? "original_name" : "original_title");
            if (name == null) continue;
            var date = Text(row, series ? "first_air_date" : "release_date");
            var title = new LibraryTitle($"tmdb:{id}", series ? "series" : "movie", name)
            {
                Poster = Image(row, "poster_path", "w500"), Background = Image(row, "backdrop_path", "original"),
                Description = Text(row, "overview"), OriginalLanguage = Text(row, "original_language"),
                ReleaseInfo = DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var release)
                    ? release.ToString("yyyy", CultureInfo.InvariantCulture) : null
            };
            credits.Add(new(title, group == "cast" ? CreditText.Decode(RawString(row, "character")) : null));
        }
        return credits.ToArray();
    }

    internal static string? ExternalImdbId(JsonElement root, int titleId) =>
        Number(Field(root, "id")) == titleId ? RawString(root, "imdb_id") : null;

    internal static int? Match(JsonElement root, bool series)
    {
        var ids = Rows(root, series ? "tv_results" : "movie_results").Select(item => Number(Field(item, "id")))
            .Where(id => id > 0).Distinct().Take(2).ToArray();
        return ids.Length == 1 ? ids[0] : null;
    }

    internal static TitleDetails? Title(JsonElement json, LibraryTitle title, int expectedId, string? expectedImdb, bool series)
    {
        var imdb = Text(Field(json, "external_ids"), "imdb_id") ?? Text(json, "imdb_id");
        if (Number(Field(json, "id")) != expectedId || expectedImdb != null && imdb != null && expectedImdb != imdb)
            return null;
        var credits = Field(json, "credits");
        var directors = series ? Rows(json, "created_by") : Rows(credits, "crew").Where(c => Text(c, "job") == "Director");
        var runtime = series ? Rows(json, "episode_run_time").Select(Number).FirstOrDefault() : Number(Field(json, "runtime"));
        var release = Text(json, series ? "first_air_date" : "release_date");
        var display = new LibraryTitle(title.ContentId, title.ContentType, Text(json, series ? "name" : "title") ?? "")
        {
            Poster = Image(json, "poster_path", "w500"), Background = Image(json, "backdrop_path", "original"),
            Description = Text(json, "overview"), Runtime = runtime is > 0 ? runtime.Value.ToString(CultureInfo.InvariantCulture) : null,
            Genres = Names(Rows(json, "genres")), OriginalLanguage = Text(json, "original_language"),
            Status = Text(json, "status"), ReleaseInfo = release is { Length: >= 4 } ? release[..4] : null
        };
        return new TitleDetails(display, [])
        {
            Trailer = Rows(Field(json, "videos"), "results")
                .Where(row => Text(row, "site") == "YouTube" && Text(row, "type") == "Trailer")
                .Select(row => Trailer.YouTube(Text(row, "key"))).FirstOrDefault(item => item != null),
            Localized = true, TmdbId = expectedId, ImdbId = imdb, TmdbRating = Rating(Field(json, "vote_average")),
            OriginalTitle = Text(json, series ? "original_name" : "original_title")
        }.WithCredits(People(Rows(credits, "cast")), People(directors));
    }

    internal static EpisodeDetails[]? Season(JsonElement root, int season)
    {
        if (Number(Field(root, "season_number")) != season) return null;
        var rows = new List<EpisodeDetails>();
        foreach (var item in Rows(root, "episodes"))
        {
            if (Number(Field(item, "episode_number")) is not { } n || n <= 0 ||
                Number(Field(item, "season_number")) is { } other && other != season) continue;
            // Deliberately no provider video ID. Translation rows only attach to existing episodes.
            var video = new Episode("", season, n, Text(item, "name") ?? "")
            {
                Thumbnail = Image(item, "still_path", "w500"),
                Released = DateTimeOffset.TryParseExact(Text(item, "air_date"), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null
            };
            rows.Add(new(video, Text(item, "overview"), Rating(Field(item, "vote_average"))));
        }
        return rows.ToArray();
    }
}
