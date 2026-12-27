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

    public async Task<PlaybackProgress?> RecordAsync(
        PlaybackSession session, long positionMs, long durationMs, bool isEnded = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sample = PlaybackProgress.Capture(
            session, positionMs, durationMs, isEnded, clock.GetUtcNow().ToUnixTimeMilliseconds());
        if (sample is null) return null;

        return await store.UpsertAsync(session.ProfileId, entries =>
        {
            var previous = session.FindProgress(entries);
            return previous is null ? sample : sample with { ProgressKey = previous.Normalize().ProgressKey };
        }, cancellationToken).ConfigureAwait(false);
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
