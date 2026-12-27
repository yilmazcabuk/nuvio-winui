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
            Watched = IsCompleted
                ? new WatchedHistory((saved?.Watched?.PlayCount ?? 0) + 1, LastUpdatedEpochMs)
                : saved?.Watched
        };
    }

    // A provider can report a completed title at 94%. Keep the original position on reload.
    public PlaybackProgress Normalize()
    {
        float? percent = ProgressPercent is float value ? Math.Clamp(value, 0f, 100f) : null;
        var completed = IsCompleted || percent >= CompletionPercent || ReachedEnd(LastPositionMs, DurationMs);
        return this with
        {
            ProgressKey = string.IsNullOrWhiteSpace(ProgressKey) ? Session.DefaultProgressKey() : ProgressKey,
            LastPositionMs = Math.Max(0, LastPositionMs),
            IsCompleted = completed,
            ProgressPercent = percent ?? (completed && DurationMs <= 0 ? 100f : null),
            // Older progress files stored the completion flag and its timestamp, but no count.
            Watched = Watched ?? (completed ? new WatchedHistory(1, LastUpdatedEpochMs) : null)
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
