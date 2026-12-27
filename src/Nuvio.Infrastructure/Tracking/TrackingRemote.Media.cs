using System.Globalization;
using System.Text.Json;
using Nuvio.Domain.Tracking;

namespace Nuvio.Infrastructure.Tracking;

public sealed partial class TrackingRemote
{
    private static string ListId(string? id) => long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture,
        out var value) && value > 0 ? value.ToString(CultureInfo.InvariantCulture) : throw Invalid();

    private static string Label(JsonElement row) =>
        (Text(row, "title") ?? Text(row, "name")) is { Length: > 0 and <= 512 } title && !title.Any(char.IsControl)
            ? title : throw Invalid();

    private static TrackingTitle? Media(JsonElement row, bool series, bool listItem = false)
    {
        var ids = Field(row, "ids");
        if (ids.ValueKind != JsonValueKind.Object) ids = row;
        string? Identifier(string kind) => Text(ids, kind) ?? Text(ids, kind + "id") ?? Text(row, kind + "_id");
        var id = TrackingTitle.ExternalId(Identifier("imdb"));
        foreach (var kind in new[] { "tmdb", "tvdb", "trakt", "simkl", "mdblist" })
        {
            var value = Identifier(kind) ?? (kind == "tmdb" && listItem ? Text(row, "id") : null);
            id ??= TrackingTitle.ExternalId(kind + ":" + value);
        }
        if (id == null) return null;
        var name = Text(row, "title") ?? Text(row, "name") ?? id;
        return name.Length is > 0 and <= 512 && !name.Any(char.IsControl) ? new(id, name, series) : null;
    }

    private static TrackingTitle? Item(JsonElement row)
    {
        if (Field(row, "movie").ValueKind == JsonValueKind.Object) return Media(Field(row, "movie"), false);
        var episode = Field(row, "episode");
        var show = Field(row, "show");
        if (show.ValueKind != JsonValueKind.Object) show = Field(row, "anime");
        if (show.ValueKind != JsonValueKind.Object) show = Field(episode, "show");
        var title = Media(show, true);
        if (title == null || episode.ValueKind != JsonValueKind.Object) return title;
        return Episode(title, episode, Number(episode, "season"));
    }

    private static TrackingTitle? Episode(TrackingTitle title, JsonElement episode, int? season)
    {
        var mapping = Field(episode, "tvdb");
        var mappedSeason = Number(episode, "tvdb_season") ?? Number(mapping, "season");
        var mappedEpisode = Number(episode, "tvdb_number") ?? Number(mapping, "episode");
        var number = Number(episode, "number") ?? Number(episode, "episode");
        if (mappedSeason >= 0 && mappedEpisode > 0) (season, number) = (mappedSeason, mappedEpisode);
        return season >= 0 && number > 0 ? title with { Season = season, Episode = number } : null;
    }

    private static TrackingPosition[] Playback(JsonElement payload)
    {
        var result = new List<TrackingPosition>();
        foreach (var row in Rows(payload))
        {
            if (Item(row) is not { } title || title.Series != title.HasEpisode) continue;
            if (!double.TryParse(Text(row, "progress"), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)
                || !double.IsFinite(percent) || percent is <= 0 or >= 100) continue;
            var stamp = Text(row, "paused_at") ?? Text(row, "updated_at");
            var updated = DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var date) ? date.ToUnixTimeMilliseconds() : 0;
            result.Add(new(title, percent, updated));
        }
        return result.OrderByDescending(p => p.UpdatedAt).DistinctBy(p => (p.Title.Id, p.Title.Season, p.Title.Episode)).ToArray();
    }

    private static TrackingTitle[] Unique(IEnumerable<TrackingTitle?> titles) => titles.OfType<TrackingTitle>()
        .DistinctBy(t => (t.Id, t.Series, t.Season, t.Episode)).ToArray();
}
