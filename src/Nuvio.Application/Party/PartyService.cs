using Nuvio.Application.Player;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Party;

/// <summary>Each player or companion gets one ephemeral seat. Its device ID survives network interruptions.</summary>
public sealed class PartyService(IPartyRemote remote, AccountProfile profile, TimeProvider clock,
    Action<CancellationToken> guard, Func<CancellationToken, Task> verify, Func<IPartyAudio>? audio = null)
{
    public PartySession Open(PlaybackSession? session = null, IVideoPlayer? player = null)
    {
        if ((session == null) != (player == null) || session != null && session.ProfileId != profile.ProfileIndex)
            throw new ArgumentException("Use the active profile to open a watch party.");
        // Room previews can be read with an invitation code. Never share profile image URLs.
        var color = new ProfileIdentity(profile.Name, profile.AvatarColorHex).HasValidColor ? profile.AvatarColorHex : null;
        var identity = new PartyIdentity(Guid.NewGuid().ToString("N"), profile.Name, profile.ProfileIndex, color);
        return new(remote, identity, clock, guard, verify, session == null ? null : PartyMedia.From(session), player, audio);
    }
}
