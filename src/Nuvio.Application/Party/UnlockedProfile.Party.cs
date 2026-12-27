using Nuvio.Application.Party;

namespace Nuvio.Application.Accounts;

public sealed partial class UnlockedProfile
{
    public PartyService? CreateParty(TimeProvider clock, Func<IPartyAudio>? audio = null) =>
        connection is IPartyRemote { PartiesEnabled: true } remote
            ? new(remote, Profile, clock, ct => Check(Profile.ProfileIndex, ct),
                ct => VerifyOwnerAsync(Profile.ProfileIndex, ct), audio)
            : null;
}
