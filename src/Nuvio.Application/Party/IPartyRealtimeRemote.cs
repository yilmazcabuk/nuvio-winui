using Nuvio.Domain.Party;

namespace Nuvio.Application.Party;

public enum PartyReadiness { Unknown, Ready, Buffering, Companion, Loading, Disconnected, Paused, Away }
public enum PartyReaction { Heart, Laugh, Wow, Clap, Sad, Fire }
public readonly record struct PartyPresence(PartyReadiness Status, string? MediaKey);

public abstract record PartyUpdate
{
    public sealed record State(PartyPlayback Playback) : PartyUpdate;
    public sealed record Chat(PartyMessage Message) : PartyUpdate;
    public sealed record Presence(IReadOnlyDictionary<Guid, PartyPresence> Changes) : PartyUpdate;
    public sealed record Reaction(Guid Member, PartyReaction Kind) : PartyUpdate;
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
    Task TrackAsync(PartyPresence presence, CancellationToken ct);
    Task ReactAsync(PartyReaction reaction, CancellationToken ct);
    Task<PartyUpdate> ReceiveAsync(CancellationToken ct);
}
