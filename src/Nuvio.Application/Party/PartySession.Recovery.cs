using Nuvio.Application.Player;
using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Party;

public sealed partial class PartySession
{
    public bool NeedsEpisodeSource { get; private set; }
    public event Action? EpisodeChanged;

    private void SwitchEpisode(PartyMedia target)
    {
        if (player?.Snapshot is { IsPaused: false, IsEnded: false }) player.SetPaused(true);
        SuspendPlayer();
        NeedsEpisodeSource = !IsCompanion;
        Media = target;
    }

    /// <summary>Keep the seat and its heartbeat while the player is being replaced on the UI thread.</summary>
    public void SuspendPlayer()
    {
        if (player == null) return;
        StopVoice();
        RestorePlayerRate();
        player = null;
    }

    /// <summary>Only the original profile and the room's current movie or episode may inherit this seat.</summary>
    public bool TryResumePlayer(PlaybackSession session, IVideoPlayer replacement)
    {
        if (IsCompanion || player != null || lifetime.IsCancellationRequested || Media == null ||
            session.ProfileId != identity.ProfileIndex || PartyMedia.From(session)?.Key != Media.Key ||
            Snapshot?.Party?.Media.Key != Media.Key) return false;

        player = replacement;
        NeedsEpisodeSource = false;
        ResetPlayerTracking();
        Follow(force: true);
        return true;
    }
}
