namespace Nuvio.Domain.Playback;

/// <summary>Native progress rows use millisecond offsets. Progress keys are opaque server identities.</summary>
public sealed record ProgressEntry(
    string ProgressKey, string ContentId, string ContentType, string VideoId, int? Season, int? Episode,
    long Position, long Duration, long LastWatched);

public sealed record WatchedItem(
    string ContentId, string ContentType, string Title, int? Season, int? Episode, long WatchedAt);

public sealed record HistoryCursors(long Progress, long Watched);
public sealed record HistorySnapshot<T>(IReadOnlyList<T> Items, long Cursor);
public sealed record HistoryDelta<T>(long EventId, string Operation, T Item);
public sealed record HistoryPage<T>(IReadOnlyList<HistoryDelta<T>> Events, long NextCursor, bool HasMore);
