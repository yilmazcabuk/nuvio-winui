using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

/// <summary>The player may receive an expiring URL. Only the session belongs in history.</summary>
public sealed class PlaybackRequest(PlaybackSession session, string source, string? originalLanguage = null)
{
    public PlaybackSession Session { get; } = session;
    public string? OriginalLanguage { get; } = originalLanguage;
    internal bool WaitForRoom { get; private init; }
    public PlaybackRequest ForParty() => new(Session, Source, OriginalLanguage) { WaitForRoom = true };
    internal string Source { get; } = !string.IsNullOrWhiteSpace(source)
        ? source : throw new ArgumentException("Choose a playable source.", nameof(source));
}
