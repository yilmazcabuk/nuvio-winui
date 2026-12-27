using System.Globalization;

namespace Nuvio.Domain.Playback;

/// <summary>A watched record belongs to a movie or episode. Progress additionally owns an opaque storage key.</summary>
public readonly record struct HistoryIdentity(string ContentId, int? Season, int? Episode)
{
    public static HistoryIdentity Of(PlaybackSession session) =>
        new(session.ParentMetaId, session.SeasonNumber, session.EpisodeNumber);

    public static HistoryIdentity? ForCatalog(string type, string id, int? season, int? episode)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return type?.Trim().ToLowerInvariant() switch
        {
            "movie" or "film" when season == null && episode == null => new(id, null, null),
            "series" or "show" or "tv" or "tvshow" or "anime" when season >= 0 && episode >= 0 => new(id, season, episode),
            // Whole-series markers are not individual episodes.
            _ => null
        };
    }

    public string DefaultType() => Season.HasValue ? "series" : "movie";

    public static long WatchedMilliseconds(long timestamp) =>
        timestamp is >= 19000101000000 and <= 29991231235959 &&
        DateTimeOffset.TryParseExact(timestamp.ToString(CultureInfo.InvariantCulture), "yyyyMMddHHmmss",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var compact)
            ? compact.ToUnixTimeMilliseconds() : timestamp;

    // The native endpoint trims keys. Rewriting an existing opaque key could target a different record.
    public static bool SafeToken(string value) =>
        !string.IsNullOrWhiteSpace(value) && value == value.Trim() && !value.Any(char.IsControl) &&
        !value.Contains("://", StringComparison.Ordinal) && !value.Contains('\\') &&
        !value.StartsWith('/') && !value.All(c => c == '.') && WellFormed(value);

    // JSON and URI encoding replace an unmatched surrogate with U+FFFD, which can be a real provider ID.
    internal static bool WellFormed(string? value)
    {
        if (value == null) return false;
        for (var i = 0; i < value.Length; i++)
        {
            if (!char.IsSurrogate(value[i])) continue;
            if (!char.IsSurrogatePair(value, i)) return false;
            i++;
        }
        return true;
    }
}

public sealed class HistoryConflictException(string message) : Exception(message);
