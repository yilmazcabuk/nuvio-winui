using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Nuvio.Application.Catalog;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Infrastructure.Streams;

internal static partial class AddonPayload
{
    internal static bool ValidId([NotNullWhen(true)] string? id) =>
        !string.IsNullOrWhiteSpace(id) && id.Length <= 1024 && !id.Any(char.IsControl) && !id.Contains("://");

    internal static AddonManifest Manifest(JsonElement root, bool allowSearch)
    {
        if (Value(root, "error").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.False))
            throw new StreamDiscoveryException("The add-on reported an error. Check its configuration.");
        var catalogs = new List<AddonCatalog>();
        foreach (var item in Rows(root, "catalogs", optional: true))
        {
            var id = Text(item, "id");
            var type = LibraryTitle.NormalizeCatalogType(Text(item, "type"));
            if (!ValidId(id) || type is null) continue;
            bool needsInput = false, requiresOther = false, search = false, skip = false;
            ReadExtras("extra");
            ReadExtras("extraSupported");
            ReadExtras("extraRequired");

            void ReadExtras(string key)
            {
                if (Value(item, key) is not { ValueKind: JsonValueKind.Array } fields) return;
                foreach (var field in fields.EnumerateArray())
                {
                    var name = field.ValueKind == JsonValueKind.String ? field.GetString() : Text(field, "name");
                    search |= name == "search";
                    skip |= name == "skip";
                    if (key != "extraRequired" &&
                        !Value(field, "isRequired").ToString().Equals("true", StringComparison.OrdinalIgnoreCase)) continue;
                    needsInput = true;
                    requiresOther |= name != "search";
                }
            }
            catalogs.Add(new AddonCatalog(type, id, needsInput)
            {
                Name = Label(item, "name"),
                SupportsSearch = search && !requiresOther,
                SupportsSkip = skip
            });
        }
        bool streams = false, metadata = false;
        var subtitles = new List<SubtitleResource>();
        if (Value(root, "resources") is { ValueKind: JsonValueKind.Array } resources)
        {
            var defaultTypes = Restrictions(root, "types", []);
            var defaultPrefixes = Restrictions(root, "idPrefixes", []);
            var defaultStreams = SupportsStreamType(Value(root, "types"));
            foreach (var resource in resources.EnumerateArray())
            {
                var name = resource.ValueKind == JsonValueKind.String ? resource.GetString() : Text(resource, "name");
                switch (name?.Trim().ToLowerInvariant())
                {
                    case "meta": metadata = true; break;
                    case "stream":
                        var streamTypes = Value(resource, "types");
                        streams |= streamTypes.ValueKind == JsonValueKind.Undefined ? defaultStreams : SupportsStreamType(streamTypes);
                        break;
                    case "subtitle":
                    case "subtitles":
                        // String resources inherit both defaults. Objects can override either restriction independently.
                        if (subtitles.Count < 32 && Restrictions(resource, "types", defaultTypes) is { } types &&
                            (types.Length == 0 || types.Any(type => SubtitleCapabilities.NormalizeType(type) != null)) &&
                            Restrictions(resource, "idPrefixes", defaultPrefixes) is { } prefixes)
                            subtitles.Add(new(types, prefixes));
                        break;
                }
            }
        }
        if (!catalogs.Any(c => !c.RequiresExtras || allowSearch && c.SupportsSearch) && !streams && subtitles.Count == 0)
            throw new StreamDiscoveryException("This add-on has no supported catalogs, streams or subtitles.");
        return new(catalogs, new(subtitles, subtitles.Count > 0 && catalogs.Count == 0 && !streams && !metadata));
    }

    private static bool SupportsStreamType(JsonElement types) =>
        types.ValueKind == JsonValueKind.Undefined || types.ValueKind == JsonValueKind.Array &&
        types.EnumerateArray().Any(type => type.ValueKind == JsonValueKind.String &&
            LibraryTitle.NormalizeCatalogType(type.GetString()) != null);

    private static string[]? Restrictions(JsonElement resource, string name, string[]? fallback)
    {
        var values = Value(resource, name);
        if (values.ValueKind == JsonValueKind.Undefined) return fallback;
        if (values.ValueKind != JsonValueKind.Array) return null;
        if (values.GetArrayLength() == 0) return fallback;
        var items = values.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString()!.Trim()).Where(value => ValidId(value)).Distinct(StringComparer.Ordinal)
            .Take(128).ToArray();
        // Ignore malformed declarations without turning a restricted resource into a wildcard.
        return items.Length == 0 ? null : items;
    }

    internal static CatalogPage Page(JsonElement root, string type)
    {
        var titles = new List<LibraryTitle>();
        int consumed = 0;
        foreach (var item in Rows(root, "metas"))
        {
            consumed++;
            var id = Text(item, "id");
            var name = Label(item, "name");
            var kind = Text(item, "type");
            if (!ValidId(id) || name is null || kind != null && LibraryTitle.NormalizeCatalogType(kind) != type)
                continue;
            titles.Add(ReadTitle(item, id, type, name, Artwork(item, "banner")));
            if (titles.Count == 100) break;
        }
        return new(titles, consumed);
    }

    // The catalog preview and the full metadata endpoint share the same display fields.
    private static LibraryTitle ReadTitle(JsonElement item, string id, string type, string name, string? banner = null) => new(id, type, name)
    {
        Poster = Artwork(item, "poster"),
        Background = banner ?? Backdrop(item),
        Logo = Artwork(item, "logo"),
        PosterShape = Label(item, "posterShape")?.ToUpperInvariant() ?? "POSTER",
        Description = Label(item, "description"),
        Status = Label(item, "status"),
        ReleaseInfo = Label(item, "releaseInfo") ?? Year(item, "releaseInfo") ?? Year(item, "year"),
        OriginalLanguage = ContentLanguage.Resolve(
            Text(item, "originalLanguage") ?? Text(item, "original_language") ?? Text(item, "language"),
            Text(item, "country")),
        Runtime = Label(item, "runtime") ??
            (Number(item, "runtime", out var minutes) && minutes > 0 ? minutes.ToString(CultureInfo.InvariantCulture) : null),
        ImdbRating = Score(item, "imdbRating"),
        Genres = Genres(item)
    };

    internal static IReadOnlyList<Episode> Episodes(JsonElement root)
    {
        var episodes = new List<Episode>();
        foreach (var item in Rows(Value(root, "meta"), "videos"))
        {
            var id = Text(item, "id");
            var title = Label(item, "title") ?? Label(item, "name");
            if (!ValidId(id) || title is null || Value(item, "available").ValueKind == JsonValueKind.False ||
                !Number(item, "season", out var season) || !Number(item, "episode", out var episode)) continue;
            var released = Text(item, "released");
            episodes.Add(new Episode(id, season, episode, title)
            {
                Thumbnail = Artwork(item, "thumbnail"),
                Released = DateTimeOffset.TryParse(released, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var date) ? date : null
            });
        }
        return episodes;
    }

    internal static IReadOnlyList<StreamOption> Streams(JsonElement root)
    {
        var streams = new List<StreamOption>();
        foreach (var item in Rows(root, "streams"))
        {
            var hints = Value(item, "behaviorHints");
            if (!AddonStreamProvider.TryGetDirectUrl(Text(item, "url"), out var url) ||
                Unsupported(item) || Unsupported(hints)) continue;
            streams.Add(new StreamOption(Label(item, "name") ?? "Direct stream",
                Label(item, "description") ?? Label(item, "title") ?? "", url)
            {
                Filename = Label(hints, "filename"),
                VideoHash = Label(hints, "videoHash"),
                VideoSize = long.TryParse(Value(hints, "videoSize").ToString(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var size) && size > 0 ? size : null
            });
        }
        return streams;
    }

    // Direct playback cannot supply provider-specific headers, DRM or external resolvers.
    private static bool Unsupported(JsonElement obj)
    {
        if (obj.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return false;
        if (obj.ValueKind != JsonValueKind.Object) return true;
        foreach (var field in obj.EnumerateObject())
        {
            if (field.Value.ValueKind == JsonValueKind.Null) continue;
            if (field.Name is "infoHash" or "fileIdx" or "externalUrl" or "ytId" or "clientResolve" or "nzbUrl"
                or "proxyHeaders" or "headers" or "requestHeaders" or "responseHeaders" or "clearKeys" or "drm")
                return true;
            if (field.Name == "notWebReady" && field.Value.ValueKind == JsonValueKind.True) return true;
            if (field.Name == "type" && field.Value.ToString().ToLowerInvariant() is
                "torrent" or "p2p" or "external" or "usenet" or "youtube" or "magnet") return true;
        }
        return false;
    }

    private static JsonElement Value(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? value : default;

    private static string? Text(JsonElement item, string key) =>
        Value(item, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static string? Label(JsonElement item, string key)
    {
        var text = Text(item, key)?.Trim();
        return string.IsNullOrEmpty(text) || text.Contains("://") ? null : text;
    }

    private static bool Number(JsonElement item, string key, out int value) =>
        int.TryParse(Value(item, key).ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private static string? Year(JsonElement item, string key) =>
        Number(item, key, out var year) && year is >= 1000 and <= 9999 ? year.ToString(CultureInfo.InvariantCulture) : null;

    private static string? Backdrop(JsonElement item) =>
        Artwork(item, "background") ?? Artwork(item, "landscapePoster");

    private static string? Artwork(JsonElement item, string key) =>
        AddonStreamProvider.TryGetDirectUrl(Text(item, key), out var url) ? url : null;

    private static string[] Genres(JsonElement item) =>
        Value(item, "genres") is { ValueKind: JsonValueKind.Array } genres
            ? genres.EnumerateArray().Where(g => g.ValueKind == JsonValueKind.String)
                .Select(g => g.GetString()!.Trim()).Where(g => g.Length > 0 && !g.Contains("://")).Take(32).ToArray()
            : [];

    private static IEnumerable<JsonElement> Rows(JsonElement root, string key, bool optional = false)
    {
        var rows = Value(root, key);
        if (optional && root.ValueKind == JsonValueKind.Object && rows.ValueKind == JsonValueKind.Undefined)
            return [];
        if (rows.ValueKind != JsonValueKind.Array)
            throw new StreamDiscoveryException("The add-on returned an invalid list.");
        return rows.EnumerateArray();
    }
}
