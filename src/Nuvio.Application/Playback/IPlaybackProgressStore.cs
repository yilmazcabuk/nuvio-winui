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
}
