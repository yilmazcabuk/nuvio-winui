using Nuvio.Domain.Party;

namespace Nuvio.Application.Party;

public enum PartyReadiness { Unknown, Ready, Buffering, Companion }

public abstract record PartyUpdate
{
    public sealed record State(PartyPlayback Playback) : PartyUpdate;
    public sealed record Chat(PartyMessage Message) : PartyUpdate;
    public sealed record Presence(IReadOnlyDictionary<Guid, PartyReadiness> Changes) : PartyUpdate;
    public sealed record Departed(Guid Member) : PartyUpdate;
    public sealed record Ended : PartyUpdate;
    public sealed record Refresh : PartyUpdate;
}

public interface IPartyRealtimeRemote
{
    Task<IPartyChannel> ConnectPartyAsync(Guid room, Guid seat, CancellationToken ct);
}

public interface IPartyChannel : IDisposable
{
    Task TrackAsync(PartyReadiness status, CancellationToken ct);
    Task<PartyUpdate> ReceiveAsync(CancellationToken ct);
}
