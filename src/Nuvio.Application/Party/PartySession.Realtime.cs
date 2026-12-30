using System.Collections.Concurrent;
using Nuvio.Application.Accounts;

namespace Nuvio.Application.Party;

public sealed partial class PartySession
{
    private readonly ConcurrentDictionary<Guid, PartyReadiness> presence = new();
    private CancellationTokenSource? subscription;
    private IPartyChannel? channel;
    private long reconnectAt;
    private int backoff;
    private bool publishing;
    private PartyReadiness published;

    public bool RealtimeConnected => channel != null;
    public bool RefreshRequested { get; private set; }
    public event Action<string?>? RealtimeChanged;

    public PartyReadiness Readiness(Guid member) => Snapshot?.MemberId == member
        ? LocalReadiness : presence.GetValueOrDefault(member);

    private PartyReadiness LocalReadiness => IsCompanion ? PartyReadiness.Companion :
        player?.Snapshot is { IsReady: true, IsBuffering: false, Error: null } && pendingRevision == null
            ? PartyReadiness.Ready : PartyReadiness.Buffering;

    // Called by the player/companion timer. Keep receive continuations on the owning dispatcher.
    public void MaintainRealtime()
    {
        if (!Connected || remote is not IPartyRealtimeRemote server || Snapshot?.MemberId is not Guid seat) return;
        if (subscription == null && Now >= reconnectAt)
        {
            subscription = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            _ = ListenAsync(server, RoomId, seat, subscription);
        }
        if (subscription is { } active && channel is { } socket && !publishing)
        {
            var status = LocalReadiness;
            if (status != published) _ = PublishAsync(active, socket, status);
        }
    }

    private async Task ListenAsync(IPartyRealtimeRemote server, Guid room, Guid seat, CancellationTokenSource connection)
    {
        var ct = connection.Token;
        try
        {
            using var socket = await server.ConnectPartyAsync(room, seat, ct);
            ct.ThrowIfCancellationRequested();
            guard(ct);
            channel = socket;
            RefreshRequested = true; // Include any events lost between the snapshot and subscription.
            while (true)
            {
                var update = await socket.ReceiveAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (update is PartyUpdate.Ended || update is PartyUpdate.Departed left && left.Member == seat)
                    StopVoice();
                await gate.WaitAsync(ct);
                string? notice;
                try
                {
                    guard(ct);
                    backoff = 0;
                    notice = ApplyUpdate(update, seat);
                }
                finally { gate.Release(); }
                RealtimeChanged?.Invoke(notice);
                if (ct.IsCancellationRequested) break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) when (error is PartyException or AccountException)
        {
            // Network failure alone does not revoke a seat. Heartbeats reconcile membership.
        }
        finally
        {
            if (subscription == connection)
            {
                StopRealtime();
                RefreshRequested = true;
                backoff = Math.Min(30, backoff == 0 ? 2 : backoff * 2);
                reconnectAt = Now + backoff * 1000L;
                RealtimeChanged?.Invoke(null);
            }
            connection.Dispose();
        }
    }

    private string? ApplyUpdate(PartyUpdate update, Guid seat)
    {
        if (Snapshot is not { Party: { } room } state) return null;
        switch (update)
        {
            case PartyUpdate.Ended:
                Reset();
                return "The party ended.";
            case PartyUpdate.Departed left when left.Member == seat:
                Reset();
                return "You are no longer in the room.";
            case PartyUpdate.State(var playback):
                if (!playback.ValidFor(room.Media.Key) || playback.MemberId is not Guid sender ||
                    !state.Members.Any(m => m.Id == sender) || room.HostOnly && room.HostMemberId != sender ||
                    room.Playback is { } current && playback.Seq > current.Seq + 1)
                {
                    RefreshRequested = true;
                    break;
                }
                if (playback.IsNewerThan(room.Playback))
                {
                    Snapshot = state with { Party = room with { Playback = playback } };
                    Follow(force: true);
                }
                else if (playback.Seq == room.Playback?.Seq && playback != room.Playback)
                    RefreshRequested = true;
                break;
            case PartyUpdate.Chat(var message):
                Merge([message with { Mine = message.MemberId == seat }]);
                break;
            case PartyUpdate.Presence(var changes):
                foreach (var (id, status) in changes)
                {
                    if (status == PartyReadiness.Unknown) presence.TryRemove(id, out _);
                    else if (presence.Count < 100 || presence.ContainsKey(id)) presence[id] = status;
                }
                break;
            default:
                // Membership, permissions, media changes and missed events require a verified snapshot.
                RefreshRequested = true;
                break;
        }
        return null;
    }

    private async Task PublishAsync(CancellationTokenSource connection, IPartyChannel socket, PartyReadiness status)
    {
        publishing = true;
        try
        {
            await socket.TrackAsync(status, connection.Token);
            if (subscription == connection) published = status;
        }
        catch (Exception error) when (error is OperationCanceledException or PartyException)
        {
            if (subscription == connection) connection.Cancel();
        }
        finally
        {
            if (subscription == connection) publishing = false;
        }
    }

    private void StopRealtime()
    {
        var previous = subscription;
        subscription = null;
        channel = null;
        published = PartyReadiness.Unknown;
        publishing = false;
        presence.Clear();
        reconnectAt = 0;
        RefreshRequested = false;
        previous?.Cancel();
    }
}
