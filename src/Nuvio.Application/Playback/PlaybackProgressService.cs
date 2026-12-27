using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

public sealed class PlaybackProgressService(IPlaybackProgressStore store, TimeProvider clock)
{
    public async Task<long> ResumeAsync(
        PlaybackSession session, long actualDurationMs, CancellationToken cancellationToken = default)
    {
        var entries = await store.ReadAsync(session.ProfileId, cancellationToken).ConfigureAwait(false);
        return session.FindProgress(entries)?.ResumePosition(actualDurationMs) ?? 0;
    }

    public Task<PlaybackProgress?> RecordAsync(
        PlaybackSession session, long positionMs, long durationMs, bool isEnded = false,
        CancellationToken cancellationToken = default) =>
        RecordCheckpointAsync(session, positionMs, durationMs, isEnded, startsPlayback: false, cancellationToken);

    internal async Task<ExternalPlayback> HandoffAsync(
        PlaybackSession session, PlaybackProgress? checkpoint, CancellationToken ct)
    {
        // Reuse the paused checkpoint, avoiding a second read of the entire profile at handoff.
        var baseline = checkpoint ?? session.FindProgress(await store.ReadAsync(session.ProfileId, ct).ConfigureAwait(false));
        return new ExternalPlayback(session, async result =>
        {
            if (result.DurationMs <= 0 || result.PositionMs < 0 || result.PositionMs > result.DurationMs) return;
            var sample = PlaybackProgress.Capture(baseline?.Session ?? session,
                result.PositionMs, result.DurationMs, result.Ended, clock.GetUtcNow().ToUnixTimeMilliseconds());
            if (sample == null) return;

            // Compare inside the store transaction. A later seek, manual mark or removal wins.
            if (baseline == null)
                await store.UpsertAsync(session.ProfileId, entries => session.FindProgress(entries) ??
                    sample.WithHistory(entries, startsPlayback: false), default).ConfigureAwait(false);
            else
                await store.UpdateAsync(session, saved => saved == baseline
                    ? sample.WithHistory([saved], startsPlayback: false) : saved, default).ConfigureAwait(false);
        });
    }

    public async Task<PlaybackProgress?> MarkWatchedAsync(
        PlaybackSession session, bool watched, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
        if (!watched)
            return await store.UpdateAsync(session, saved => saved.MarkWatched(false, now), ct).ConfigureAwait(false);

        return await store.UpsertAsync(session.ProfileId, entries =>
        {
            var saved = session.FindProgress(entries) ??
                new PlaybackProgress(session, session.DefaultProgressKey(), 0, 0, now, false);
            return saved.MarkWatched(true, now);
        }, ct).ConfigureAwait(false);
    }

    public Task<PlaybackProgress?> SetHiddenAsync(
        PlaybackSession session, bool hidden, CancellationToken ct = default) =>
        store.UpdateAsync(session, saved => saved.SetHidden(hidden), ct);

    internal async Task<PlaybackProgress?> RecordCheckpointAsync(
        PlaybackSession session, long positionMs, long durationMs, bool isEnded, bool startsPlayback,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sample = PlaybackProgress.Capture(
            session, positionMs, durationMs, isEnded, clock.GetUtcNow().ToUnixTimeMilliseconds());
        if (sample is null) return null;

        return await store.UpsertAsync(session.ProfileId, entries => sample.WithHistory(entries, startsPlayback),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PlaybackProgress>> ListAsync(
        int profileId, CancellationToken cancellationToken = default)
    {
        var entries = await store.ReadAsync(profileId, cancellationToken).ConfigureAwait(false);
        return entries.Select(entry => entry.Normalize())
            .OrderByDescending(entry => entry.LastUpdatedEpochMs)
            .ThenBy(entry => entry.ProgressKey, StringComparer.Ordinal)
            .ToArray();
    }
}
