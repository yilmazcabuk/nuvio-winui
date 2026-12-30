using Nuvio.Application.Party;
using Nuvio.Application.Player;
using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Party;

public sealed class PartyPlayerRecoveryTests
{
    private static readonly PlaybackSession Episode = new(1, "tt123", "first", "Show", 1, 2) { IsCatalog = true };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplacingSourceKeepsSeatAndFollowsChangesMadeDuringRecovery(bool hosting)
    {
        var room = new Room(hosting);
        using var original = new Player(2);
        using var replacement = new Player(1.5);
        await using var session = room.Service.Open(Episode, original);
        if (hosting) await session.CreateAsync();
        else await session.JoinAsync("ABC234");
        var member = session.Snapshot!.MemberId!.Value;
        Assert.Equal(1, original.Rate);
        Assert.False(session.TryResumePlayer(Episode, replacement));

        session.SuspendPlayer();
        Assert.Equal(2, original.Rate);
        original.Dispose();
        Assert.False(session.IsCompanion);
        Assert.Equal(PartyReadiness.Buffering, session.Readiness(member));
        room.Position = 47_000;
        await session.RefreshAsync();
        session.Follow(force: true);
        Assert.False(session.TryResumePlayer(Episode with { EpisodeNumber = 3 }, replacement));
        Assert.False(session.TryResumePlayer(Episode with { ProfileId = 2 }, replacement));
        Assert.False(session.TryResumePlayer(Episode with { IsCatalog = false }, replacement));
        Assert.False(session.TryResumePlayer(Episode with { ParentMetaId = "other" }, replacement));
        Assert.True(session.TryResumePlayer(Episode with { VideoId = "fallback" }, replacement));
        session.Follow(force: true);
        Assert.Equal(PartyReadiness.Ready, session.Readiness(member));
        Assert.Equal(TimeSpan.FromSeconds(47), replacement.Snapshot.Position);
        Assert.True(replacement.Snapshot.IsPaused);
        Assert.Equal(1, replacement.Rate);
        Assert.Equal(member, session.Snapshot.MemberId);
        Assert.Equal(hosting, session.Snapshot.IsHost);
        Assert.Equal([hosting ? RoomAction.Create : RoomAction.Join, RoomAction.Heartbeat],
            room.Requests.Select(r => r.Action));
        Assert.Single(room.Requests.Select(r => r.Identity.DeviceId).Distinct());

        session.SuspendPlayer();
        Assert.Equal(1.5, replacement.Rate);
        await session.DisposeAsync();
        Assert.Equal(RoomAction.Leave, room.Requests.Last().Action);
        Assert.False(session.TryResumePlayer(Episode, replacement));
    }

    [Fact]
    public async Task LateVoiceConnectionForTheOldPlayerDoesNotReopenAudio()
    {
        var room = new Room(false);
        using var original = new Player();
        using var next = new Player();
        await using var session = room.Service.Open(Episode, original);
        await session.JoinAsync("ABC234");
        var connecting = session.JoinVoiceAsync();
        Assert.False(connecting.IsCompleted);
        session.SuspendPlayer();
        Assert.True(session.TryResumePlayer(Episode, next));
        var channel = new VoiceChannel();
        room.Voice.SetResult(channel);
        await connecting;
        Assert.True(channel.Disposed);
        Assert.Null(session.Voice);
    }

    [Fact]
    public async Task BackDuringJoinReleasesTheLateSeatWithoutStartingPlayback()
    {
        var room = new Room(false) { HoldJoin = true, Position = 47_000 };
        using var player = new Player();
        await using var session = room.Service.Open(Episode, player);
        var invitation = await session.PreviewAsync("ABC234");
        var joining = session.JoinAsync(invitation);
        Assert.False(joining.IsCompleted);
        await session.DisposeAsync();
        room.ContinueJoin.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => joining);
        Assert.Equal([RoomAction.Join, RoomAction.Leave], room.Requests.Select(r => r.Action));
        Assert.False(session.Connected);
        Assert.Null(session.Snapshot);
        Assert.Equal(TimeSpan.Zero, player.Snapshot.Position);
    }

    [Fact]
    public async Task HostChangingEpisodeWhileThePlayerIsSuspendedClosesTheSeat()
    {
        var room = new Room(false);
        using var player = new Player();
        await using var session = room.Service.Open(Episode, player);
        await session.JoinAsync("ABC234");
        session.SuspendPlayer();
        room.Media = room.Media with { Episode = 3 };
        Assert.True((await Assert.ThrowsAsync<PartyException>(session.RefreshAsync)).Closed);
        Assert.Equal(RoomAction.Leave, room.Requests.Last().Action);
        Assert.False(session.TryResumePlayer(Episode, player));
        Assert.Null(session.Snapshot);
    }

    private sealed class Room(bool hosting) : IPartyRemote, IPartyVoiceRemote
    {
        private readonly Guid id = Guid.NewGuid();
        private readonly PartyMember host = new(Guid.NewGuid(), "Host");
        private readonly PartyMember guest = new(Guid.NewGuid(), "Guest");
        public PartyMedia Media { get; set; } = PartyMedia.From(Episode)!;
        public long Position { get; set; }
        public bool HoldJoin { get; init; }
        public TaskCompletionSource ContinueJoin { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<RoomRequest> Requests { get; } = [];
        public PartyService Service => new(this, new("profile", 1, "Alex", false), TimeProvider.System,
            _ => { }, _ => Task.CompletedTask, () => throw new InvalidOperationException("Unexpected audio activation."));
        public bool PartiesEnabled => true;
        public bool VoiceEnabled => true;
        public TaskCompletionSource<IVoiceChannel> Voice { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IVoiceChannel> ConnectVoiceAsync(Guid room, Guid seat, CancellationToken ct) => Voice.Task;
        public Task<long> ClockAsync(CancellationToken ct) => Task.FromResult(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        public Task<PartyPreview> PreviewAsync(string code, CancellationToken ct) => Task.FromResult(new PartyPreview(Media, host, 1, 6));

        public async Task<PartySnapshot> UpdateRoomAsync(RoomRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            if (HoldJoin && request.Action == RoomAction.Join) await ContinueJoin.Task;
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var playback = new PartyPlayback(Requests.Count, true, Position, now, host.Id, Media.Key);
            var state = new PartyRoom(id, "ABC234", host.Id, true, Media, playback, 6);
            return new PartySnapshot(state, [host, guest], hosting ? host.Id : guest.Id, now);
        }

        public Task<PartyMessage[]> MessagesAsync(Guid room, string device, long after, CancellationToken ct) =>
            Task.FromResult(Array.Empty<PartyMessage>());
        public Task<PartyMessage> SendMessageAsync(Guid room, string device, string text, Guid clientId, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class VoiceChannel : IVoiceChannel
    {
        public bool Disposed { get; private set; }
        public Task StateAsync(bool muted, bool deafened, bool speaking, CancellationToken ct) => throw new NotSupportedException();
        public Task SendAsync(byte[] pcm, CancellationToken ct) => throw new NotSupportedException();
        public Task<VoicePacket> ReceiveAsync(CancellationToken ct) => throw new NotSupportedException();
        public void Dispose() => Disposed = true;
    }

    private sealed class Player(double rate = 1) : IVideoPlayer, IPartyRatePlayer
    {
        private PlaybackSnapshot state = new(TimeSpan.Zero, TimeSpan.FromMinutes(10), true, false, false, 1, null);
        private bool disposed;
        public int Width => 1;
        public int Height => 1;
        public PlaybackSnapshot Snapshot => !disposed ? state : throw new ObjectDisposedException(nameof(Player));
        public bool TryCopyFrame(Span<byte> destination) => false;
        public double Rate { get; private set; } = rate;
        public void SetRate(double rate) => Rate = rate;
        public void SetPaused(bool paused) => state = Snapshot with { IsPaused = paused };
        public void Seek(TimeSpan position) => state = Snapshot with { Position = position };
        public void SetVolume(double volume) { }
        public void Dispose() => disposed = true;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
