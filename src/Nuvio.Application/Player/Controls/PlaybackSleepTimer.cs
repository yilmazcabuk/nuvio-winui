namespace Nuvio.Application.Player.Controls;

/// <summary>Shared across source changes in a single playback session. Deadlines use a monotonic clock.</summary>
public sealed class PlaybackSleepTimer
{
    public long? Deadline { get; private set; }
    public int EpisodesRemaining { get; private set; }

    public void Cancel()
    {
        Deadline = null;
        EpisodesRemaining = 0;
    }

    public void StartMinutes(int minutes, long now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minutes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minutes, 240);
        Deadline = now + minutes * 60000L;
        EpisodesRemaining = 0;
    }

    public void StartEpisodes(int episodes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(episodes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(episodes, 12);
        EpisodesRemaining = episodes;
        Deadline = null;
    }

    public bool Expired(long now) => Deadline is { } end && now >= end;

    public bool FinishEpisode() => EpisodesRemaining > 0 && --EpisodesRemaining == 0;
}
