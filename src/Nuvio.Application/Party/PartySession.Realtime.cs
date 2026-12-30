using System.Collections.Concurrent;
using Nuvio.Application.Accounts;

namespace Nuvio.Application.Party;

public sealed partial class PartySession
{
    private readonly ConcurrentDictionary<Guid, PartyPresence> presence = new();
    private CancellationTokenSource? subscription;
    private IPartyChannel? channel;
    private long reconnectAt;
    private int backoff;
    private bool publishing;
    private PartyPresence published;

    public bool RealtimeConnected => channel != null;
    public bool RefreshRequested { get; private set; }
    public event Action<string?>? RealtimeChanged;

    public bool Away { get; set; }
    public int ReadyCount => Snapshot?.Members.Count(m => Readiness(m.Id) is
        PartyReadiness.Ready or PartyReadiness.Paused or PartyReadiness.Companion) ?? 0;
    public bool AllReady => Connected && Snapshot is { Members.Length: > 0 } state &&
        ReadyCount == state.Members.Length;

    public PartyReadiness Readiness(Guid member)
    {
        if (Snapshot?.Party is not { } room) return PartyReadiness.Unknown;
        if (!Connected) return PartyReadiness.Disconnected;
        if (Snapshot.MemberId == member) return LocalReadiness;
        if (!presence.TryGetValue(member, out var remoteStatus))
            return backoff > 0 && !RealtimeConnected ? PartyReadiness.Disconnected : PartyReadiness.Unknown;
        // Presence for the new episode can arrive before our heartbeat. Keep it by key,
        // but never release the gate using a ready signal from the previous video.
        if (remoteStatus.Status is PartyReadiness.Companion or PartyReadiness.Away or
            PartyReadiness.Disconnected or PartyReadiness.Unknown) return remoteStatus.Status;
        // Older clients omit the key. Display their status, but never count an
        // unverified player towards a host's episode wait.
        if (remoteStatus.MediaKey == null && room.Playback?.Waiting != true) return remoteStatus.Status;
        return remoteStatus.MediaKey == room.Media.Key ? remoteStatus.Status : PartyReadiness.Loading;
    }

    private PartyReadiness LocalReadiness
    {
        get
        {
            if (Away) return PartyReadiness.Away;
            if (IsCompanion) return PartyReadiness.Companion;
            var snapshot = player?.Snapshot;
            if (NeedsEpisodeSource || snapshot is { IsReady: false }) return PartyReadiness.Loading;
            if (snapshot is not { IsBuffering: false, IsEnded: false, Error: null } local || pendingRevision != null)
                return PartyReadiness.Buffering;
            return local.IsPaused && Snapshot?.Party?.Playback?.Waiting != true
                ? PartyReadiness.Paused : PartyReadiness.Ready;
        }
    }

    // Called by the player/companion timer. Keep receive continuations on the owning dispatcher.
    public void MaintainRealtime()
    {
        if (!Connected || remote is not IPartyRealtimeRemote server ||
            Snapshot is not { MemberId: Guid seat, Party: { } room }) return;
        if (subscription == null && Now >= reconnectAt)
        {
            subscription = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            _ = ListenAsync(server, RoomId, seat, subscription);
        }
        if (subscription is { } active && channel is { } socket && !publishing)
        {
            var status = new PartyPresence(LocalReadiness, room.Media.Key);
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
                if (update is PartyUpdate.Reaction reaction)
                {
                    guard(ct);
                    ReceiveReaction(reaction, seat);
                    continue;
                }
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
            case PartyUpdate.Departed left:
                presence.TryRemove(left.Member, out _);
                reactionTimes.TryRemove(left.Member, out _);
                RefreshRequested = true;
                break;
            case PartyUpdate.State(var playback):
                if (!playback.ValidFor(room.Media.Key) || room.Media.Type == "series" && playback.MediaKey == null ||
                    playback.MemberId is not Guid sender ||
                    !state.Members.Any(m => m.Id == sender) ||
                    (room.HostOnly || room.Playback?.Waiting == true || playback.Waiting) && room.HostMemberId != sender ||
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
                    if (presence.Count < 100 || presence.ContainsKey(id)) presence[id] = status;
                }
                break;
            default:
                // Membership, permissions, media changes and missed events require a verified snapshot.
                RefreshRequested = true;
                break;
        }
        return null;
    }

    private async Task PublishAsync(CancellationTokenSource connection, IPartyChannel socket, PartyPresence status)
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
        published = default;
        publishing = false;
        presence.Clear();
        reconnectAt = 0;
        RefreshRequested = false;
        previous?.Cancel();
    }
}
