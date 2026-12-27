using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

public interface IPlaybackProgressStore
{
    Task<IReadOnlyList<PlaybackProgress>> ReadAsync(int profileId, CancellationToken cancellationToken);

    /// <summary>Resolve identity against the current profile and replace that key in one transaction.</summary>
    Task<PlaybackProgress> UpsertAsync(
        int profileId,
        Func<IReadOnlyList<PlaybackProgress>, PlaybackProgress> select,
        CancellationToken cancellationToken);

    /// <summary>Publish all changed titles in a single profile transaction.</summary>
    Task<IReadOnlyList<PlaybackProgress>> UpsertManyAsync(int profileId,
        Func<IReadOnlyList<PlaybackProgress>, IReadOnlyList<PlaybackProgress>> select, CancellationToken ct);

    /// <summary>Edit an existing checkpoint without manufacturing progress for an unseen item.</summary>
    async Task<PlaybackProgress?> UpdateAsync(
        PlaybackSession session, Func<PlaybackProgress, PlaybackProgress> change, CancellationToken ct)
    {
        if (session.FindProgress(await ReadAsync(session.ProfileId, ct).ConfigureAwait(false)) == null) return null;
        return await UpsertAsync(session.ProfileId, entries => change(session.FindProgress(entries)
            ?? throw new InvalidDataException("The playback entry is no longer available.")), ct).ConfigureAwait(false);
    }
}
