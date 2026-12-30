using Nuvio.Domain.Party;

namespace Nuvio.Application.Party;

public sealed record PartyIdentity(string DeviceId, string DisplayName, int ProfileIndex, string? AvatarColor = null);
public enum RoomAction { Create, Join, Heartbeat, ChangePlayback, HostOnly, Remove, Leave, End, AdvanceEpisode, TransferHost }

public sealed record RoomRequest(RoomAction Action, PartyIdentity Identity, Guid? Room = null,
    string? Code = null, PartyMedia? Media = null, PartyPlayback? Playback = null,
    bool HostOnly = false, Guid? RemoveMember = null, Guid? TransferTo = null);

public sealed class PartyException(string message, bool closed = false) : Exception(message)
{
    public bool Closed { get; } = closed;
}

public interface IPartyRemote
{
    bool PartiesEnabled { get; }
    bool VoiceEnabled { get; }
    Task<long> ClockAsync(CancellationToken ct);
    Task<PartyPreview> PreviewAsync(string code, CancellationToken ct);
    Task<PartySnapshot> UpdateRoomAsync(RoomRequest request, CancellationToken ct);
    Task<PartyMessage[]> MessagesAsync(Guid room, string device, long after, CancellationToken ct);
    Task<PartyMessage> SendMessageAsync(Guid room, string device, string text, Guid clientId, CancellationToken ct);
}

public interface IPartyRatePlayer
{
    double Rate { get; }
    void SetRate(double rate);
}
