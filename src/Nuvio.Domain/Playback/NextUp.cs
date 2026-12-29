using System.Text;
using System.Text.RegularExpressions;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Domain.Playback;

/// <summary>Dismissal follows the completed episode, independent of provider IDs or the next release.</summary>
public readonly record struct NextUpKey(string ContentId, int Season, int Number)
{
    // Specials can be resumed, but never seed a Next Up suggestion or dismissal.
    public bool IsValid() => Season > 0 && IsValidForResume();

    public bool IsValidForResume() => Season >= 0 && Number >= 0 && ContentId is { Length: <= 1024 } &&
        HistoryIdentity.SafeToken(ContentId);

    internal bool IsSeed() => IsValid() && ContentId.ToLowerInvariant() is not
        ("tmdb" or "imdb" or "trakt" or "tmdb:" or "imdb:" or "trakt:");
}

/// <summary>A saved, unstarted show's premiere uses a synthetic dismissal seed, never a playback record.</summary>
public static class SeriesPremiere
{
    public const int CandidateLimit = 50;
    private static readonly TimeSpan Window = TimeSpan.FromDays(7);

    public static NextUpKey Key(string id) => new(id, 1, 0);

    public static bool Eligible(LibraryTitle title, int currentYear)
    {
        if (title.CatalogType() != "series" || !Key(title.ContentId).IsSeed() ||
            title.ContentId.StartsWith("srv1:", StringComparison.OrdinalIgnoreCase) ||
            title.Status?.Trim().ToLowerInvariant() is "dropped" or "paused" or "on_hold" or "on hold")
            return false;
        // "2019–2026" describes an older series. Unknown release years can still be checked.
        if (string.IsNullOrEmpty(title.ReleaseInfo)) return true;
        var year = Regex.Match(title.ReleaseInfo, "[0-9]{4}").Value;
        return !int.TryParse(year, out var start) || start >= currentYear - 1;
    }

    public static NextUp? Suggest(string id, Episode episode, DateTimeOffset now, bool showUnaired)
    {
        if (episode is not { Season: 1, Number: 1, Released: { } release }) return null;
        var age = now - release;
        if (age > Window || age < -Window || age < TimeSpan.Zero && !showUnaired) return null;
        return new(Key(id), release <= now ? release.ToUnixTimeMilliseconds() : 0);
    }

    public static TimeSpan? UntilChange(DateTimeOffset release, DateTimeOffset now, bool showUnaired)
    {
        var until = release - now;
        if (showUnaired && until > Window) return until - Window;
        if (until > TimeSpan.Zero) return until;
        return until >= -Window ? until + Window : null;
    }

    // Only recognized episode IDs identify a series in another catalog. Other IDs stay opaque.
    public static string? VideoSeriesId(string videoId)
    {
        var first = videoId.IndexOf(':');
        if (first <= 0) return null;
        if (first > 2 && videoId.StartsWith("tt", StringComparison.Ordinal) &&
            !videoId.AsSpan(2, first - 2).ContainsAnyExceptInRange('0', '9')) return videoId[..first];
        var second = videoId.IndexOf(':', first + 1);
        if (second <= first + 1) return null;
        return videoId[..first].ToLowerInvariant() is "kitsu" or "mal" or "anilist" or "anidb" or
            "tmdb" or "tvdb" or "trakt" or "simkl" ? videoId[..second] : null;
    }

    public static string NameKey(string title)
    {
        var result = new StringBuilder(title.Length);
        bool space = false;
        foreach (var c in title)
        {
            if (!char.IsLetterOrDigit(c)) { space = result.Length != 0; continue; }
            if (space) result.Append(' ');
            result.Append(char.ToLowerInvariant(c));
            space = false;
        }
        return result.ToString();
    }

    // Same-name remakes have distinct identifiers in the same namespace.
    public static bool MatchesNameAlias(string id, PlaybackSession shown)
    {
        var type = Namespace(id);
        if (type == null || id == shown.ParentMetaId) return true;
        if (type == Namespace(shown.ParentMetaId)) return false;
        return VideoSeriesId(shown.VideoId) is not { } alias || alias == id || Namespace(alias) != type;

        static string? Namespace(string value)
        {
            if (value.StartsWith("tt", StringComparison.Ordinal)) return "imdb";
            var colon = value.IndexOf(':');
            return colon > 0 ? value[..colon].ToLowerInvariant() : null;
        }
    }
}

public sealed record NextUp(NextUpKey Key, long WatchedAt)
{
    public static NextUp? From(IEnumerable<PlaybackProgress> episodes, bool preferFurthestEpisode = true)
    {
        NextUpKey? seed = null;
        (long, int, long) best = default;
        var latestPartial = long.MinValue;
        long stamp = 0;
        foreach (var item in episodes)
        {
            if (item.Session is not { IsCatalog: true, SeasonNumber: int season, EpisodeNumber: int number } session
                || season <= 0 || number < 0) continue;
            // A replay can be both watched and in progress. Keep its real position, even when hidden.
            if (!item.IsCompleted && (item.LastPositionMs > 0 || item.ProgressPercent is > 0))
                latestPartial = Math.Max(latestPartial, item.LastUpdatedEpochMs);
            if (item.Watched == null && !item.IsCompleted) continue;
            var watched = item.Watched?.LastWatchedEpochMs ?? item.LastUpdatedEpochMs;
            if (item.IsCompleted) watched = Math.Max(watched, item.LastUpdatedEpochMs);
            (long, int, long) order = preferFurthestEpisode
                ? (season, number, watched) : (watched, season, number);
            if (seed != null && order.CompareTo(best) <= 0) continue;
            best = order;
            stamp = watched;
            seed = new(session.ParentMetaId, season, number);
        }
        if (seed is not { } key || latestPartial >= stamp) return null;
        if (!key.IsSeed()) return null;
        return new(key, stamp);
    }

    // StreamDiscoveryService supplies viewing order. Never choose between conflicting episode identities.
    public Episode? Resolve(IReadOnlyList<Episode> episodes, DateTimeOffset now, bool showUnairedNextUp = false) =>
        Resolve(episodes, now, showUnairedNextUp, out _);

    public Episode? Resolve(IReadOnlyList<Episode> episodes, DateTimeOffset now, bool showUnairedNextUp,
        out DateTimeOffset? reconsiderAt)
    {
        reconsiderAt = null;
        var seed = -1;
        for (var i = 0; i < episodes.Count; i++)
        {
            var item = episodes[i];
            if (item.Season != Key.Season || item.Number != Key.Number) continue;
            if (seed >= 0) return null;
            seed = i;
        }
        if (seed < 0 && Key is { Season: 1, Number: > 0 }) seed = AbsoluteIndex(episodes);
        if (seed < 0) return null;
        for (var i = seed + 1; i < episodes.Count; i++)
        {
            var item = episodes[i];
            if (item.Season <= 0) continue;
            var rollover = item.Season != episodes[seed].Season;
            if (rollover && item.Released == null) continue;
            if (item.Released is { } release && release > now && (rollover || !showUnairedNextUp))
            {
                // A new season's optional preview window starts seven local calendar days before release.
                var eligibleAt = showUnairedNextUp
                    ? new DateTimeOffset(release.ToOffset(now.Offset).Date, now.Offset).AddDays(-7)
                    : release;
                if (eligibleAt > now)
                {
                    if (reconsiderAt == null || eligibleAt < reconsiderAt) reconsiderAt = eligibleAt;
                    continue;
                }
            }
            if (i > 0 && SameNumber(episodes[i - 1], item) ||
                i + 1 < episodes.Count && SameNumber(episodes[i + 1], item)) return null;
            return item;
        }
        return null;

        static bool SameNumber(Episode left, Episode right) =>
            left.Season == right.Season && left.Number == right.Number;
    }

    // Some providers use S1E13 for the thirteenth regular episode of a multi-season title.
    // Only translate a complete, unambiguous prefix. Missing episodes can shift every later index.
    private int AbsoluteIndex(IReadOnlyList<Episode> episodes)
    {
        int season = 1, number = 0, count = 0;
        for (var i = 0; i < episodes.Count; i++)
        {
            var episode = episodes[i];
            if (episode.Season <= 0) continue;
            if (episode.Season != season)
            {
                if (number == 0 || episode.Season != season + 1) return -1;
                season = episode.Season;
                number = 0;
            }
            if (episode.Number != ++number) return -1;
            if (++count != Key.Number) continue;
            if (season == 1 || i + 1 < episodes.Count && episodes[i + 1].Season == season &&
                episodes[i + 1].Number == number) return -1;
            return i;
        }
        return -1;
    }
}
