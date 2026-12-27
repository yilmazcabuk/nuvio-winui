using Nuvio.Domain.Streams;

namespace Nuvio.Domain.Playback;

/// <summary>Dismissal follows the completed episode, independent of provider IDs or the next release.</summary>
public readonly record struct NextUpKey(string ContentId, int Season, int Number)
{
    public bool IsValid() => Season > 0 && Number >= 0 && ContentId is { Length: <= 1024 } &&
        HistoryIdentity.SafeToken(ContentId);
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
        if (!key.IsValid() || key.ContentId.ToLowerInvariant() is "tmdb" or "imdb" or "trakt" or
            "tmdb:" or "imdb:" or "trakt:") return null;
        return new(key, stamp);
    }

    // StreamDiscoveryService supplies viewing order. Never choose between conflicting episode identities.
    public Episode? Resolve(IReadOnlyList<Episode> episodes, DateTimeOffset now, bool showUnairedNextUp = false)
    {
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
            if (item.Season == episodes[seed].Season)
            {
                if (!showUnairedNextUp && item.Released > now) continue;
            }
            else
            {
                // A new season needs a known premiere. The optional preview window uses calendar days.
                if (item.Released is not { } release) continue;
                if (release > now && (!showUnairedNextUp || (release.ToOffset(now.Offset).Date - now.Date).Days > 7))
                    continue;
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
