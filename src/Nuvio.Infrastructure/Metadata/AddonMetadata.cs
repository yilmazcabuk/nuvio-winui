using System.Globalization;
using System.Text.Json;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;
using Nuvio.Infrastructure.Metadata;

namespace Nuvio.Infrastructure.Streams;

public sealed partial class AddonStreamProvider
{
    internal Task<TitleDetails> MetadataAsync(string manifest, LibraryTitle title, CancellationToken ct) =>
        RequestAsync(Resource(manifest, "meta", title.CatalogType()!, title.ContentId),
            json => AddonPayload.Details(json, title), ct);
}

internal static partial class AddonPayload
{
    internal static TitleDetails Details(JsonElement root, LibraryTitle title)
    {
        var item = Value(root, "meta");
        if (item.ValueKind != JsonValueKind.Object ||
            Text(item, "id") is { } id && id != title.ContentId ||
            Text(item, "type") is { } type && LibraryTitle.NormalizeCatalogType(type) != title.CatalogType() ||
            !ValidId(Text(item, "id")) && Label(item, "name") == null && Value(item, "videos").ValueKind != JsonValueKind.Array)
            throw new StreamDiscoveryException("The add-on returned unrelated metadata.");

        EpisodeDetails[] episodes = [];
        if (title.CatalogType() == "series" && Value(item, "videos").ValueKind == JsonValueKind.Array)
        {
            var extras = Rows(item, "videos").Where(v => ValidId(Text(v, "id")))
                .DistinctBy(v => Text(v, "id")).ToDictionary(v => Text(v, "id")!);
            episodes = Episodes(root).DistinctBy(video => video.VideoId)
                .DistinctBy(video => (video.Season, video.Number))
                .OrderBy(video => video.Season).ThenBy(video => video.Number)
                .Select(video => new EpisodeDetails(video, Label(extras[video.VideoId], "overview") ??
                    Label(extras[video.VideoId], "description"), Score(extras[video.VideoId], "rating"))).ToArray();
        }

        var display = ReadTitle(item, title.ContentId, title.ContentType, Label(item, "name") ?? title.Name);
        var appExtras = Value(item, "app_extras");
        var cast = People(item, "cast").Concat(People(appExtras, "cast")).Concat(LinkedPeople(item, cast: true));
        var directors = People(item, "director").Concat(People(item, "directors"))
            .Concat(People(appExtras, "directors")).Concat(LinkedPeople(item, cast: false));
        return new TitleDetails(display, episodes)
        {
            Trailer = ReadTrailer(item),
            Certification = Label(item, "certification"), Country = Label(item, "country"),
            OriginalTitle = Label(item, "originalTitle"), ImdbId = Label(item, "imdb_id"),
            TmdbId = Number(item, "tmdb_id", out var tmdb) && tmdb > 0 ? tmdb : null
        }.WithCredits(cast, directors);
    }

    private static Trailer? ReadTrailer(JsonElement item)
    {
        Trailer? link = null;
        foreach (var field in new[] { "trailers", "trailerStreams" })
        {
            if (Value(item, field) is not { ValueKind: JsonValueKind.Array } rows) continue;
            foreach (var row in rows.EnumerateArray().Take(24))
            {
                var source = Text(row, "url") ?? Text(row, "source");
                if (AddonStreamProvider.TryGetDirectUrl(source, out var url) &&
                    Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant() is ".mp4" or ".webm" or ".mov" or ".m4v")
                    return new(url, null);
                link ??= Trailer.YouTube(Text(row, "ytId") ?? source);
            }
        }
        return link;
    }

    private static float? Score(JsonElement item, string field) =>
        float.TryParse(Value(item, field).ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && value is > 0 and <= 10 ? value : null;

    private static CreditProfile Person(JsonElement row, string name)
    {
        static string? PersonId(string? id) => id is { Length: >= 9 and <= 12 } &&
            id.StartsWith("nm", StringComparison.Ordinal) && id.Skip(2).All(char.IsAsciiDigit) ? id : null;
        var hasId = Number(row, "tmdbId", out var id) && id > 0 || Number(row, "tmdb_id", out id) && id > 0;
        var imdb = PersonId(Text(row, "imdbId")) ?? PersonId(Text(row, "imdb_id"));
        return new(name, Artwork(row, "photo"), CreditText.Decode(Text(row, "character")), hasId ? id : null, imdb);
    }

    private static IEnumerable<CreditProfile> People(JsonElement item, string key)
    {
        var value = Value(item, key);
        if (value.ValueKind == JsonValueKind.String)
        {
            foreach (var part in value.GetString()!.Split(',', 65).Take(64))
                if (CreditText.Decode(part) is { } name) yield return new(name);
            yield break;
        }

        IEnumerable<JsonElement> rows = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [value];
        foreach (var row in rows.Take(64))
        {
            if (row.ValueKind == JsonValueKind.String)
            {
                if (CreditText.Decode(row.GetString()) is { } text) yield return new(text);
            }
            else if (CreditText.Decode(Text(row, "name")) is { } name)
                yield return Person(row, name);
        }
    }

    private static IEnumerable<CreditProfile> LinkedPeople(JsonElement item, bool cast)
    {
        if (Value(item, "links") is not { ValueKind: JsonValueKind.Array } links) yield break;
        foreach (var row in links.EnumerateArray().Take(128))
        {
            var category = Label(row, "category")?.ToLowerInvariant();
            if (cast ? category is not ("cast" or "actor" or "actors") : category is not ("director" or "directors"))
                continue;
            if (CreditText.Decode(Text(row, "name")) is { } name) yield return Person(row, name);
        }
    }
}
