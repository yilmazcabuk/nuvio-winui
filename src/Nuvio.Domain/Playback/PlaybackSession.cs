namespace Nuvio.Domain.Playback;

/// <summary>The profile and title that opened the player stay fixed through its final callback.</summary>
public sealed record PlaybackSession(
    int ProfileId,
    string ParentMetaId,
    string VideoId,
    string Title,
    int? SeasonNumber = null,
    int? EpisodeNumber = null)
{
    // Existing preview files contain only local sessions. A provider ID can resemble a Windows path.
    public bool IsCatalog { get; init; }

    public string DefaultProgressKey() =>
        SeasonNumber is int season && EpisodeNumber is int episode
            ? FormattableString.Invariant($"{ParentMetaId}_s{season}e{episode}")
            : ParentMetaId;

    public bool IsSameItem(PlaybackSession other) =>
        ProfileId == other.ProfileId && IsCatalog == other.IsCatalog && ParentMetaId == other.ParentMetaId &&
        SeasonNumber == other.SeasonNumber && EpisodeNumber == other.EpisodeNumber;

    // A provider may reuse video IDs across shows or change the ID for a given episode.
    // Retain its opaque storage key, preferring an exact video match within that episode.
    public PlaybackProgress? FindProgress(IEnumerable<PlaybackProgress> entries) =>
        entries.Where(entry => IsSameItem(entry.Session))
            .OrderByDescending(entry => entry.Session.VideoId == VideoId)
            .ThenByDescending(entry => entry.LastUpdatedEpochMs)
            .ThenByDescending(entry => entry.LastPositionMs)
            .ThenByDescending(entry => entry.DurationMs)
            .ThenByDescending(entry => entry.Session.VideoId, StringComparer.Ordinal)
            .ThenByDescending(entry => entry.IsCompleted)
            .ThenByDescending(entry => entry.ProgressPercent)
            .ThenByDescending(entry => entry.Session.Title, StringComparer.Ordinal)
            .ThenByDescending(entry => entry.ProgressKey, StringComparer.Ordinal)
            .FirstOrDefault();
}
