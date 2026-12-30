using Nuvio.Application.Accounts;
using Nuvio.Application.Player;
using Nuvio.Domain.Party;

namespace Nuvio.Application.Party;

public sealed partial class PartySession : IAsyncDisposable
{
    private readonly IPartyRemote remote;
    private readonly PartyIdentity identity;
    private readonly TimeProvider clock;
    private readonly Action<CancellationToken> guard;
    private readonly Func<CancellationToken, Task> verify;
    private IVideoPlayer? player;
    private readonly Func<IPartyAudio>? audio;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private long offset;
    private long cursor;
    private long retryChatAt;
    private int chatGeneration;
    private Guid? retryId;
    private string? retryText;
    private long Now => clock.GetUtcNow().ToUnixTimeMilliseconds();
    public long RoomTime => Now + offset;
    public PartyMedia? Media { get; }
    public PartySnapshot? Snapshot { get; private set; }
    public bool Connected { get; private set; }
    public bool IsCompanion { get; }
    public bool CanControl => Connected && Snapshot?.CanControl == true;
    public PartyMessage[] Chat { get; private set; } = [];
    public bool ChatUnavailable { get; private set; }

    internal PartySession(IPartyRemote remote, PartyIdentity identity, TimeProvider clock, Action<CancellationToken> guard,
        Func<CancellationToken, Task> verify, PartyMedia? media, IVideoPlayer? player, Func<IPartyAudio>? audio)
    {
        this.remote = remote;
        this.identity = identity;
        this.clock = clock;
        this.guard = guard;
        this.verify = verify;
        this.player = player;
        IsCompanion = player == null;
        this.audio = audio;
        Media = media;
    }

    public Task CreateAsync() => RunAsync(async ct =>
    {
        if (Snapshot != null || Media == null || player?.Snapshot.IsReady != true)
            throw new PartyException("Open a catalog title first.");
        await verify(ct);
        var start = Now;
        SetClock(await remote.ClockAsync(ct), start);
        if (player?.Snapshot is not { IsReady: true, Error: null } local)
            throw new PartyException("Open a catalog title first.");
        var state = new PartyPlayback(1, local.IsPaused, (long)local.Position.TotalMilliseconds, RoomTime, MediaKey: Media.Key);
        await ChangeAsync(new(RoomAction.Create, identity, Media: Media, Playback: state), ct);
    });

    public Task JoinAsync(string input) => RunAsync(async ct =>
    {
        if (Snapshot != null) throw new PartyException("Leave this room first.");
        var code = PartySnapshot.ParseCode(input) ?? throw new PartyException("Enter a six-character room code.");
        await verify(ct);
        var preview = await remote.PreviewAsync(code, ct);
        ThrowError(preview.Error);
        if (preview.Media == null || !IsCompanion && preview.Media.Key != Media?.Key)
            throw new PartyException("Open the same title and episode as the host before joining.");
        if (preview.Members >= preview.MaxMembers) throw new PartyException("This room is full.");
        await ChangeAsync(new(RoomAction.Join, identity, Code: code), ct);
    });

    public async Task RefreshAsync()
    {
        await RunAsync(async ct =>
        {
            RefreshRequested = false;
            await ChangeAsync(new(RoomAction.Heartbeat, identity, RoomId), ct);
        });
        await RefreshChatAsync();
    }

    public Task SetHostOnlyAsync(bool value) => RunAsync(ct =>
        ChangeAsync(new(RoomAction.HostOnly, identity, RequireHost(), HostOnly: value), ct));

    public Task RemoveAsync(Guid member) => RunAsync(ct =>
    {
        var room = RequireHost();
        if (member == Snapshot!.MemberId || !Snapshot.Members.Any(m => m.Id == member))
            throw new PartyException("Choose another member.");
        return ChangeAsync(new(RoomAction.Remove, identity, room, RemoveMember: member), ct);
    });

    public Task LeaveAsync(bool end = false)
    {
        // A confirmed exit silences the microphone even if a prior request still owns the gate.
        StopVoice();
        return RunAsync(async ct =>
        {
            var room = end ? RequireHost() : RoomId;
            var result = await remote.UpdateRoomAsync(new(end ? RoomAction.End : RoomAction.Leave, identity, room), ct);
            ThrowError(result.Error);
            Reset();
        });
    }

    public Task SendAsync(string message) => RunAsync(async ct =>
    {
        var text = message.Trim();
        if (text.Length is 0 or > 500) throw new PartyException("Write a message of up to 500 characters.");
        if (retryText != text) (retryId, retryText) = (Guid.NewGuid(), text);
        PartyMessage row;
        try { row = await remote.SendMessageAsync(RoomId, identity.DeviceId, text, retryId!.Value, ct); }
        catch (AccountException error) when (!error.ProfileRetired)
        {
            guard(ct);
            throw new PartyException(error.Message);
        }
        guard(ct);
        Merge([row]);
        retryText = null;
    });

    private async Task RefreshChatAsync()
    {
        if (Snapshot?.Party is not { } room || Now < retryChatAt) return;
        var generation = chatGeneration;
        var ct = lifetime.Token;
        PartyMessage[] rows;
        try { rows = await remote.MessagesAsync(room.Id, identity.DeviceId, cursor, ct); }
        catch (Exception error) when (error is AccountException or PartyException)
        {
            await RunAsync(_ =>
            {
                if (generation != chatGeneration) return Task.CompletedTask;
                if (error is PartyException { Closed: true } or AccountException { ProfileRetired: true })
                    return Task.FromException(error);
                ChatUnavailable = true;
                retryChatAt = Now + 4000;
                return Task.CompletedTask;
            });
            return;
        }
        await RunAsync(_ =>
        {
            if (generation != chatGeneration) return Task.CompletedTask;
            ChatUnavailable = false;
            if (rows.Length > 0)
            {
                Merge(rows);
                cursor = Math.Max(cursor, rows.Max(row => row.Id));
            }
            return Task.CompletedTask;
        });
    }

    // A POST can return a newer row before the previous GET catches up. Only a GET advances the cursor.
    private void Merge(PartyMessage[] rows) => Chat = Chat.Concat(rows).DistinctBy(m => m.Id)
        .OrderBy(m => m.Id).TakeLast(100).ToArray();

    private Guid RoomId => Snapshot?.Party?.Id ?? throw new PartyException("Join a room first.");
    private Guid RequireHost() => Connected && Snapshot?.IsHost == true
        ? RoomId : throw new PartyException("Only the host can do this.");

    private async Task RunAsync(Func<CancellationToken, Task> operation)
    {
        var ct = lifetime.Token;
        await gate.WaitAsync(ct);
        try
        {
            guard(ct);
            await operation(ct);
            guard(ct);
        }
        catch (AccountException error)
        {
            if (error.ProfileRetired) Reset();
            else Disconnect();
            throw new PartyException(error.Message, error.ProfileRetired);
        }
        catch (PartyException error)
        {
            if (error.Closed) Reset();
            throw;
        }
        finally { gate.Release(); }
    }

    private void SetClock(long server, long started)
    {
        if (server is <= 0 or >= 253402300800000) throw new PartyException("Invalid room clock.");
        offset = server - started - Math.Max(0, Now - started) / 2;
    }

    private async Task ChangeAsync(RoomRequest request, CancellationToken ct)
    {
        var start = Now;
        var response = await remote.UpdateRoomAsync(request, ct);
        guard(ct);
        ThrowError(response.Error);
        if (response.Party is not { } room || response.MemberId is not { } seat ||
            room.Id == Guid.Empty || room.Media == null || PartySnapshot.ParseCode(room.Code) != room.Code ||
            room.MaxMembers is <= 0 or > 100 || response.Members.Length > room.MaxMembers ||
            response.Members.Any(m => m == null || m.Id == Guid.Empty) || !response.Members.Any(m => m.Id == seat) ||
            request.Code != null && request.Code != room.Code ||
            Snapshot is { } current && (current.Party!.Id != room.Id || current.MemberId != seat))
            throw new PartyException("The room could not be verified.", true);

        if (!IsCompanion && room.Media.Key != Media?.Key)
        {
            Reset();
            await remote.UpdateRoomAsync(new(RoomAction.Leave, identity, room.Id), ct);
            throw new PartyException("The host changed the title. Open the same title before rejoining.", true);
        }
        var previous = Snapshot?.Party;
        if (room.Playback != null && !room.Playback.ValidFor(room.Media.Key))
            throw new PartyException("The room returned an invalid playback state.");
        // A heartbeat is authoritative on equal sequences (older servers allow simultaneous writers).
        if (previous?.Media.Key == room.Media.Key && previous.Playback != null &&
            (room.Playback == null || room.Playback.Seq < previous.Playback.Seq))
            room = room with { Playback = previous.Playback };
        SetClock(response.ServerTimeMs, start);
        var recovered = !Connected;
        if (previous == null) ResetPlayerTracking();
        Snapshot = response with { Party = room };
        Connected = true;
        if (recovered || previous?.Playback != room.Playback) Follow(force: true);
    }

    private static void ThrowError(string? error)
    {
        if (error == null) return;
        throw error switch
        {
            "party_not_found" => new PartyException("Room not found.", true),
            "not_member" or "removed" => new PartyException("You are no longer in the room.", true),
            "party_ended" => new PartyException("The party ended.", true),
            "party_full" => new PartyException("This room is full."),
            "not_host" => new PartyException("The host has restricted the controls."),
            "rate_limited" => new PartyException("Please wait before trying again."),
            _ => new PartyException("The service could not complete this action.")
        };
    }

    private void Disconnect()
    {
        Connected = false;
        StopVoice();
        StopRealtime();
        RestorePlayerRate();
    }

    private void Reset()
    {
        Disconnect();
        Snapshot = null;
        Chat = [];
        backoff = 0;
        chatGeneration++;
        ChatUnavailable = false;
        retryChatAt = 0;
        cursor = 0;
        retryText = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (lifetime.IsCancellationRequested) return;
        lifetime.Cancel();
        var room = Snapshot?.Party;
        Reset();
        if (room == null) return;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            guard(deadline.Token);
            await remote.UpdateRoomAsync(new(RoomAction.Leave, identity, room.Id), deadline.Token);
        }
        catch (Exception error) when (error is OperationCanceledException or PartyException or AccountException) { }
    }
}
