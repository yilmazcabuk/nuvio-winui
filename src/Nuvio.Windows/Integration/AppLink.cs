namespace Nuvio.Windows.Integration;

public enum LinkKind { Details, Downloads, Party, Addon }

/// <summary>Only navigation requests. Credentials, file opens and executable commands have no URL route.</summary>
public sealed record AppLink
{
    public LinkKind Kind { get; }
    public string Value { get; }
    public string MediaType { get; }
    internal string Wire => Kind switch
    {
        LinkKind.Details => $"nuvio://details/{MediaType}/{Value}",
        LinkKind.Downloads => "nuvio://downloads",
        LinkKind.Party => "nuvio://party/" + Value,
        _ => "stremio" + Value[5..]
    };

    private AppLink(LinkKind kind, string value = "", string mediaType = "") =>
        (Kind, Value, MediaType) = (kind, value, mediaType);

    public override string ToString() => Kind.ToString();

    // A previous release may be listening in the Kotlin profile. Never forward opaque IDs, private
    // party codes, provider configurations, query strings or authentication callbacks across that boundary.
    internal string? PublicLegacyUrl()
    {
        if (Kind == LinkKind.Downloads) return "nuvio://downloads";
        if (Kind == LinkKind.Details)
        {
            var number = Value.StartsWith("tt", StringComparison.Ordinal) ? Value[2..] :
                Value.StartsWith("tmdb:", StringComparison.Ordinal) ? Value[5..] : "";
            if (number.Length is > 0 and <= 15 && number.All(char.IsAsciiDigit))
                return $"nuvio://details/{MediaType}/{Value}";
        }
        return null;
    }

    public static AppLink? Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 4096 || input.Any(char.IsControl)) return null;
        var wire = input.Trim();
        if (!wire.StartsWith("nuvio://", StringComparison.OrdinalIgnoreCase) &&
            !wire.StartsWith("stremio://", StringComparison.OrdinalIgnoreCase)) return null;
        if (wire.Contains('\\') || wire.Contains('#') || !Uri.TryCreate(wire, UriKind.Absolute, out var url) ||
            url.Host.Length == 0 || url.UserInfo.Length != 0 || url.Authority.Contains('@') ||
            wire[(wire.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('/', '?')[0].Contains('@')) return null;
        var path = url.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(item => Uri.UnescapeDataString(item).Trim()).ToArray();
        string? Param(params string[] names)
        {
            foreach (var name in names)
            foreach (var part in url.Query.TrimStart('?').Split('&'))
            {
                var kv = part.Split('=', 2);
                if (kv.Length == 2 && kv[0] == name && Uri.UnescapeDataString(kv[1]).Trim() is { Length: > 0 } value)
                    return value;
            }
            return null;
        }
        static string? Type(string? type) => type?.ToLowerInvariant() switch
        {
            "movie" or "movies" or "film" or "films" => "movie",
            "series" or "show" or "shows" or "tv" or "tvshow" or "tvshows" => "series",
            _ => null
        };
        AppLink? Details(string? type, string? raw, bool tmdb = false)
        {
            if (Type(type) is not { } media || string.IsNullOrWhiteSpace(raw)) return null;
            var id = raw.StartsWith("imdb:", StringComparison.Ordinal) ? raw[5..] : raw;
            if (tmdb && !id.StartsWith("tmdb:", StringComparison.Ordinal)) id = "tmdb:" + id;
            return id is { Length: > 0 and <= 256 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '.' or '-' or '_') &&
                id is not ("." or ".." or "tmdb:") ? new(LinkKind.Details, id, media) : null;
        }

        var host = url.Host.ToLowerInvariant();
        if (url.Scheme == "nuvio" && url.IsDefaultPort)
        {
            var first = path.FirstOrDefault();
            var second = path.ElementAtOrDefault(1);
            var type = Param("type", "mediaType", "media_type");
            switch (host)
            {
                case "auth": return null;
                case "downloads": return new(LinkKind.Downloads);
                case "party":
                    var code = (first ?? Param("code"))?.Replace("-", "").Replace(" ", "").ToUpperInvariant();
                    return code is { Length: 6 } && code.All(char.IsAsciiLetterOrDigit) ? new(LinkKind.Party, code) : null;
                case "meta":
                    if (type != null)
                    {
                        var imdb = Param("id", "imdb", "imdbId", "imdb_id");
                        var tmdb = Param("tmdb", "tmdbId", "tmdb_id");
                        if (Details(type, imdb ?? tmdb, imdb == null) is { } detail) return detail;
                    }
                    return Details(first, second);
                case "detail": case "details": case "open": case "watch": return Details(first, second);
                case "imdb": case "tmdb":
                    return Type(first) != null ? Details(first, second, host == "tmdb") : Details(type, first, host == "tmdb");
                default:
                    if (Type(host) != null) return Details(host, first);
                    break;
            }
        }
        if (!host.Contains('.') && host != "localhost" && !host.Any(char.IsAsciiDigit)) return null;
        if (path.Any(part => part.Any(char.IsControl)) || Uri.UnescapeDataString(url.Query).Any(char.IsControl)) return null;
        string manifest = "https" + wire[wire.IndexOf(':')..];
        return Uri.TryCreate(manifest, UriKind.Absolute, out var check) && check.Host == url.Host && check.UserInfo.Length == 0
            ? new(LinkKind.Addon, manifest) : null;
    }
}
