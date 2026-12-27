namespace Nuvio.Domain.Playback;

public sealed record WatchedHistory(int PlayCount, long LastWatchedEpochMs);

public sealed record PlaybackProgress(
    PlaybackSession Session,
    string ProgressKey,
    long LastPositionMs,
    long DurationMs,
    long LastUpdatedEpochMs,
    bool IsCompleted,
    float? ProgressPercent = null,
    bool HistoryOnly = false,
    WatchedHistory? Watched = null)
{
    private const long FirstCheckpointMs = 1_000;
    private const long MinimumContentDurationMs = 121_000;
    private const int CompletionPercent = 90;

    // Turning off the badge must not erase counted plays or turn a manual edit into another play.
    public WatchedHistory? ClearedWatch { get; init; }
    public bool ManualCompletion { get; init; }

    // A short, known duration usually indicates a provider's temporary error clip.
    private static bool IsPlaceholder(long durationMs) => durationMs is > 0 and < MinimumContentDurationMs;

    public static bool ReachedEnd(long positionMs, long durationMs, bool isEnded = false) =>
        isEnded ? !IsPlaceholder(durationMs) :
            durationMs >= MinimumContentDurationMs && (double)positionMs / durationMs >= CompletionPercent / 100d;

    public static PlaybackProgress? Capture(
        PlaybackSession session, long positionMs, long durationMs, bool isEnded, long nowEpochMs)
    {
        if (IsPlaceholder(durationMs)) return null;
        positionMs = Math.Max(0, positionMs);
        durationMs = Math.Max(0, durationMs);
        var completed = ReachedEnd(positionMs, durationMs, isEnded);
        if (!completed && positionMs < FirstCheckpointMs) return null;

        return new PlaybackProgress(session, session.DefaultProgressKey(),
            completed && durationMs > 0 ? durationMs : positionMs,
            durationMs, nowEpochMs, completed, completed && durationMs == 0 ? 100f : null);
    }

    public PlaybackProgress WithHistory(IEnumerable<PlaybackProgress> entries, bool startsPlayback)
    {
        var saved = Session.FindProgress(entries)?.Normalize();
        // A threshold crossing, repeated EOF notifications and close may all describe one play.
        if (!startsPlayback && IsCompleted && saved?.IsCompleted == true) return saved;
        return this with
        {
            ProgressKey = saved?.ProgressKey ?? ProgressKey,
            ClearedWatch = IsCompleted ? null : saved?.ClearedWatch,
            Watched = IsCompleted
                ? new WatchedHistory(((saved?.Watched ?? saved?.ClearedWatch)?.PlayCount ?? 0) + 1, LastUpdatedEpochMs)
                : saved?.Watched
        };
    }

    public PlaybackProgress MarkWatched(bool watched, long nowEpochMs)
    {
        var current = Normalize();
        if (watched)
        {
            if (current.IsCompleted) return current;
            return current with
            {
                IsCompleted = true,
                ManualCompletion = true,
                Watched = current.Watched ?? current.ClearedWatch ?? new WatchedHistory(1, nowEpochMs),
                ClearedWatch = null
            };
        }
        if (current.Watched == null) return current;
        // Restore a real partial checkpoint, but never resurrect an automatic end position as a resume.
        var reset = current.IsCompleted && !current.ManualCompletion;
        return current with
        {
            IsCompleted = false,
            ManualCompletion = false,
            LastPositionMs = reset ? 0 : current.LastPositionMs,
            ProgressPercent = reset ? null : current.ProgressPercent,
            ClearedWatch = current.Watched,
            Watched = null
        };
    }

    public PlaybackProgress SetHidden(bool hidden)
    {
        var current = Normalize();
        if (current.HistoryOnly == hidden || hidden && current.ResumePosition(0) == 0) return current;
        return current with { HistoryOnly = hidden };
    }

    // A provider can report a completed title at 94%. Keep the original position on reload.
    public PlaybackProgress Normalize()
    {
        float? percent = ProgressPercent is float value ? Math.Clamp(value, 0f, 100f) : null;
        var completed = IsCompleted || percent >= CompletionPercent || ReachedEnd(LastPositionMs, DurationMs);
        if (completed && !ManualCompletion && DurationMs <= 0) percent ??= 100f;
        var key = string.IsNullOrWhiteSpace(ProgressKey) ? Session.DefaultProgressKey() : ProgressKey;
        var position = Math.Max(0, LastPositionMs);
        // Older progress files stored the completion flag and its timestamp, but no count.
        var watched = Watched ?? (completed ? new WatchedHistory(1, LastUpdatedEpochMs) : null);
        if (key == ProgressKey && position == LastPositionMs && completed == IsCompleted &&
            percent == ProgressPercent && watched == Watched) return this;

        return this with
        {
            ProgressKey = key,
            LastPositionMs = position,
            IsCompleted = completed,
            ProgressPercent = percent,
            Watched = watched
        };
    }

    public long ResumePosition(long actualDurationMs)
    {
        var saved = Normalize();
        if (saved.IsCompleted || HistoryOnly) return 0;
        var duration = actualDurationMs > 0 ? actualDurationMs : DurationMs;
        if (duration <= 0) return saved.LastPositionMs;
        if (DurationMs > 0 && saved.LastPositionMs > 0) return Math.Min(saved.LastPositionMs, duration);
        if (saved.ProgressPercent is float percent) return (long)(duration * (percent / 100f));
        return Math.Min(saved.LastPositionMs, duration);
    }
}
