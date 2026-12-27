using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

public interface INextUpRestorer
{
    Task RestoreNextUpAsync(IReadOnlyList<string> seriesIds, CancellationToken ct);
}

/// <summary>The history transaction succeeded. Callers should publish and sync the committed marks.</summary>
public sealed class NextUpRestoreException(Exception cause)
    : Exception("Watch history was saved, but Next Up could not be restored.", cause);

public sealed class PlaybackProgressService(IPlaybackProgressStore store, TimeProvider clock,
    INextUpRestorer? nextUp = null)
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
        if (!watched)
            return await store.UpdateAsync(session, saved =>
                saved.MarkWatched(false, clock.GetUtcNow().ToUnixTimeMilliseconds()), ct).ConfigureAwait(false);
        return (await MarkWatchedBatchAsync([session], ct).ConfigureAwait(false))[0];
    }

    public async Task<IReadOnlyList<PlaybackProgress>> MarkWatchedBatchAsync(
        IReadOnlyList<PlaybackSession> sessions, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (sessions.Count == 0) return [];
        var slot = sessions[0].ProfileId;
        if (sessions.Any(s => s.ProfileId != slot))
            throw new ArgumentException("Choose titles from one profile.", nameof(sessions));
        var items = sessions.DistinctBy(s => (s.IsCatalog, HistoryIdentity.Of(s))).ToArray();
        var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var marked = await store.UpsertManyAsync(slot, entries => items.Select(session =>
        {
            var saved = session.FindProgress(entries) ??
                new PlaybackProgress(session, session.DefaultProgressKey(), 0, 0, now, false);
            return saved.MarkWatched(true, now);
        }).ToArray(), ct).ConfigureAwait(false);
        if (nextUp != null)
        {
            var series = items.Where(s => s.IsCatalog && s.SeasonNumber != null && s.EpisodeNumber != null)
                .Select(s => s.ParentMetaId).Distinct(StringComparer.Ordinal).ToArray();
            if (series.Length != 0)
            {
                try { await nextUp.RestoreNextUpAsync(series, ct).ConfigureAwait(false); }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    throw new NextUpRestoreException(error);
                }
            }
        }
        return marked;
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
