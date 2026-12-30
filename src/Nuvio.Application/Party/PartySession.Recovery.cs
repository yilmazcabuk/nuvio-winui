using Nuvio.Application.Player;
using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Party;

public sealed partial class PartySession
{
    /// <summary>Keep the seat and its heartbeat while the player is being replaced on the UI thread.</summary>
    public void SuspendPlayer()
    {
        if (player == null) return;
        StopVoice();
        RestorePlayerRate();
        player = null;
    }

    /// <summary>Only the original profile and catalog movie or episode may inherit this seat.</summary>
    public bool TryResumePlayer(PlaybackSession session, IVideoPlayer replacement)
    {
        if (player != null || lifetime.IsCancellationRequested || Media == null ||
            session.ProfileId != identity.ProfileIndex || PartyMedia.From(session)?.Key != Media.Key ||
            Snapshot?.Party?.Media.Key != Media.Key) return false;

        player = replacement;
        ResetPlayerTracking();
        Follow(force: true);
        return true;
    }
}
