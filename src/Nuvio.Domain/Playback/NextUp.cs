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
    public static NextUp? From(IEnumerable<PlaybackProgress> episodes)
    {
        PlaybackProgress? seed = null;
        var latestPartial = long.MinValue;
        foreach (var item in episodes)
        {
            if (item.Session is not { IsCatalog: true, SeasonNumber: > 0, EpisodeNumber: >= 0 } session) continue;
            // A replay can be both watched and in progress. Keep its real position, even when hidden.
            if (!item.IsCompleted && (item.LastPositionMs > 0 || item.ProgressPercent is > 0))
                latestPartial = Math.Max(latestPartial, item.LastUpdatedEpochMs);
            if (item.Watched == null && !item.IsCompleted) continue;
            if (seed == null || session.SeasonNumber > seed.Session.SeasonNumber ||
                session.SeasonNumber == seed.Session.SeasonNumber && session.EpisodeNumber > seed.Session.EpisodeNumber)
                seed = item;
        }
        if (seed == null) return null;
        var stamp = seed.Watched?.LastWatchedEpochMs ?? seed.LastUpdatedEpochMs;
        if (latestPartial >= stamp) return null;
        var key = new NextUpKey(seed.Session.ParentMetaId, seed.Session.SeasonNumber!.Value, seed.Session.EpisodeNumber!.Value);
        return key.IsValid() ? new(key, stamp) : null;
    }

    // StreamDiscoveryService supplies viewing order. Never choose between conflicting episode identities.
    public Episode? Resolve(IReadOnlyList<Episode> episodes, DateTimeOffset now)
    {
        var seed = -1;
        for (var i = 0; i < episodes.Count; i++)
        {
            var item = episodes[i];
            if (item.Season != Key.Season || item.Number != Key.Number) continue;
            if (seed >= 0) return null;
            seed = i;
        }
        if (seed < 0) return null;
        for (var i = seed + 1; i < episodes.Count; i++)
        {
            var item = episodes[i];
            if (item.Season <= 0 || item.Released > now) continue;
            if (i > 0 && SameNumber(episodes[i - 1], item) ||
                i + 1 < episodes.Count && SameNumber(episodes[i + 1], item)) return null;
            return item;
        }
        return null;

        static bool SameNumber(Episode left, Episode right) =>
            left.Season == right.Season && left.Number == right.Number;
    }
}
