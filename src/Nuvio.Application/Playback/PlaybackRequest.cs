using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

/// <summary>The player may receive an expiring URL. Only the session belongs in history.</summary>
public sealed class PlaybackRequest(PlaybackSession session, string source)
{
    public PlaybackSession Session { get; } = session;
    internal string Source { get; } = !string.IsNullOrWhiteSpace(source)
        ? source : throw new ArgumentException("Choose a playable source.", nameof(source));
}
