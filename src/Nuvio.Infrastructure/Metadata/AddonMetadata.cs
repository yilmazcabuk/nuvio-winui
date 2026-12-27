using System.Globalization;
using System.Text.Json;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Playback;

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

        var display = new LibraryTitle(title.ContentId, title.ContentType, Label(item, "name") ?? title.Name)
        {
            Poster = Artwork(item, "poster"), Background = Artwork(item, "background"),
            Description = Label(item, "description"), ReleaseInfo = Label(item, "releaseInfo"),
            OriginalLanguage = ContentLanguage.Resolve(
                Text(item, "originalLanguage") ?? Text(item, "original_language") ?? Text(item, "language"),
                Text(item, "country")),
            Runtime = Label(item, "runtime"), ImdbRating = Score(item, "imdbRating"), Genres = Genres(item)
        };
        return new(display, episodes)
        {
            Trailer = ReadTrailer(item),
            Cast = Names(item, "cast"), Directors = Names(item, "director"),
            Certification = Label(item, "certification"), Country = Label(item, "country"),
            OriginalTitle = Label(item, "originalTitle"), ImdbId = Label(item, "imdb_id"),
            TmdbId = Number(item, "tmdb_id", out var tmdb) && tmdb > 0 ? tmdb : null
        };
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

    private static string[] Names(JsonElement item, string key) =>
        Value(item, key) is { ValueKind: JsonValueKind.Array } rows
            ? rows.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!.Trim()).Where(s => s.Length != 0 && !s.Contains("://"))
                .Distinct().Take(24).ToArray()
            : Label(item, key) is { } name ? [name] : [];
}
