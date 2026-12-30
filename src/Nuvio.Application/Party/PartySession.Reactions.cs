using System.Collections.Concurrent;
using Nuvio.Application.Accounts;

namespace Nuvio.Application.Party;

public sealed partial class PartySession
{
    private readonly ConcurrentDictionary<Guid, long> reactionTimes = new();
    public event Action<Guid, PartyReaction>? ReactionReceived;

    // Reactions have no history or retry queue. A failed send never holds the room
    // command gate, and a late completion cannot echo into a different room.
    public async Task SendReactionAsync(PartyReaction reaction)
    {
        if (!Enum.IsDefined(reaction)) throw new PartyException("Unknown reaction.");
        if (!Connected || channel is not { } socket || subscription is not { } connection ||
            Snapshot?.MemberId is not Guid seat)
            throw new PartyException("Reactions require a live room connection.");
        var ct = connection.Token;
        try
        {
            guard(ct);
            if (!AllowReaction(seat)) return;
            await socket.ReactAsync(reaction, ct);
            if (subscription != connection || ct.IsCancellationRequested) return;
            guard(ct);
        }
        catch (AccountException error)
        {
            // A profile change invalidates this connection in the same way as a failed heartbeat.
            if (subscription == connection)
            {
                if (error.ProfileRetired) Reset();
                else Disconnect();
                RealtimeChanged?.Invoke(error.Message);
            }
            throw new PartyException(error.Message, error.ProfileRetired);
        }
        catch (PartyException)
        {
            if (subscription == connection) connection.Cancel();
            throw;
        }
        ReactionReceived?.Invoke(seat, reaction);
    }

    private void ReceiveReaction(PartyUpdate.Reaction reaction, Guid seat)
    {
        if (reaction.Member != seat && Enum.IsDefined(reaction.Kind) &&
            Snapshot?.Members.Any(m => m.Id == reaction.Member) == true && AllowReaction(reaction.Member))
            ReactionReceived?.Invoke(reaction.Member, reaction.Kind);
    }

    private bool AllowReaction(Guid seat)
    {
        long now = Now;
        return reactionTimes.TryAdd(seat, now) ||
            reactionTimes.TryGetValue(seat, out long last) && now - last >= 1000 &&
            reactionTimes.TryUpdate(seat, now, last);
    }
}
