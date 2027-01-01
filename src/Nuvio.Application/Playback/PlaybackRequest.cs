using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

/// <summary>Temporary transport state for a replacement player. Contains no provider URL.</summary>
public sealed record PlaybackTransition(PlaybackSession Session, TimeSpan? Position, bool Paused,
    double Volume, double LastAudibleVolume, bool? AmbientOverride = null);

/// <summary>The player may receive an expiring URL. Only the session belongs in history.</summary>
public sealed class PlaybackRequest(PlaybackSession session, string source, string? originalLanguage = null)
{
    public PlaybackSession Session { get; } = session;
    public string? OriginalLanguage { get; } = originalLanguage;
    internal bool WaitForRoom { get; private init; }
    public PlaybackTransition? Transition { get; private init; }
    public PlaybackRequest ForParty() => new(Session, Source, OriginalLanguage)
    {
        WaitForRoom = true, Transition = Transition
    };

    public PlaybackRequest Continuing(PlaybackTransition? previous)
    {
        if (previous == null || previous.Session.ProfileId != Session.ProfileId ||
            previous.Session.IsCatalog != Session.IsCatalog || previous.Session.ParentMetaId != Session.ParentMetaId)
            return this;
        // A different episode has its own resume point. Keep the viewer's local audio and pause choices.
        return new(Session, Source, OriginalLanguage)
        {
            WaitForRoom = WaitForRoom,
            Transition = previous.Session.IsSameItem(Session) ? previous :
                previous with { Position = null, AmbientOverride = null }
        };
    }
    internal string Source { get; } = !string.IsNullOrWhiteSpace(source)
        ? source : throw new ArgumentException("Choose a playable source.", nameof(source));
}
