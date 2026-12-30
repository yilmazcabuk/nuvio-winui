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
        Assert.Equal(PartyReadiness.Paused, session.Readiness(member));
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
    public async Task HostChangingSeriesWhileThePlayerIsSuspendedClosesTheSeat()
    {
        var room = new Room(false);
        using var player = new Player();
        await using var session = room.Service.Open(Episode, player);
        await session.JoinAsync("ABC234");
        session.SuspendPlayer();
        room.Media = room.Media with { MetaId = "unrelated", Episode = 3 };
        Assert.True((await Assert.ThrowsAsync<PartyException>(session.RefreshAsync)).Closed);
        Assert.Equal(RoomAction.Leave, room.Requests.Last().Action);
        Assert.False(session.TryResumePlayer(Episode, player));
        Assert.Null(session.Snapshot);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GuestFollowsNextEpisodeOnTheSameSeatAndRejectsAnOldSource(bool alreadySwitching)
    {
        var room = new Room(false);
        using var original = new Player(2);
        using var replacement = new Player();
        await using var session = room.Service.Open(Episode, original);
        await session.JoinAsync("ABC234");
        var seat = session.Snapshot!.MemberId!.Value;
        await session.SendAsync("See you in episode three");
        if (alreadySwitching)
        {
            session.SuspendPlayer();
            original.Dispose();
        }
        else original.SetPaused(false);
        int changes = 0;
        session.EpisodeChanged += () => changes++;
        room.Media = room.Media with { Episode = 3 };
        room.Waiting = true;
        await session.RefreshAsync();
        await session.RefreshAsync();
        Assert.Equal(1, changes);
        Assert.Equal(seat, session.Snapshot.MemberId);
        Assert.Equal(room.Media, session.Media);
        Assert.Equal("See you in episode three", Assert.Single(session.Chat).Body);
        Assert.True(session.NeedsEpisodeSource);
        Assert.False(session.IsCompanion);
        Assert.Equal(PartyReadiness.Loading, session.Readiness(seat));
        Assert.Equal(2, original.Rate);
        if (!alreadySwitching) Assert.True(original.Snapshot.IsPaused);
        Assert.False(session.TryResumePlayer(Episode, replacement));
        Assert.True(session.TryResumePlayer(Episode with { EpisodeNumber = 3, VideoId = "local-id" }, replacement));
        Assert.False(session.NeedsEpisodeSource);
        Assert.True(replacement.Snapshot.IsPaused);
        Assert.Equal(PartyReadiness.Ready, session.Readiness(seat));
        Assert.Equal([RoomAction.Join, RoomAction.Heartbeat, RoomAction.Heartbeat], room.Requests.Select(r => r.Action));
    }

    [Fact]
    public async Task HostPublishesEpisodeAndWaitTogetherThenCanResumeEvenWithMissingPresence()
    {
        var room = new Room(true);
        using var original = new Player();
        using var replacement = new Player();
        await using var session = room.Service.Open(Episode, original);
        await session.CreateAsync();
        var target = room.Media with { Season = 2, Episode = 1 };
        foreach (var invalid in new[] { room.Media, room.Media with { Episode = 1 },
            target with { MetaId = "another-series" }, target with { Episode = 0 } })
            await Assert.ThrowsAsync<PartyException>(() => session.AdvanceEpisodeAsync(invalid));
        Assert.Single(room.Requests);

        bool replaced = false;
        session.EpisodeChanged += () =>
        {
            Assert.True(session.NeedsEpisodeSource);
            replaced = session.TryResumePlayer(Episode with { SeasonNumber = 2, EpisodeNumber = 1 }, replacement);
        };
        await session.AdvanceEpisodeAsync(target);
        var change = room.Requests.Last();
        Assert.Equal(RoomAction.AdvanceEpisode, change.Action);
        Assert.Equal(target, change.Media);
        Assert.Equal(target.Key, change.Playback!.MediaKey);
        Assert.True(change.Playback.Waiting && change.Playback.Paused);
        Assert.Equal(0, change.Playback.PositionMs);
        Assert.True(replaced);
        Assert.True(replacement.Snapshot.IsPaused);
        Assert.False(session.AllReady);
        await session.PlaybackAsync(position: 7000);
        Assert.True(room.Requests.Last().Playback!.Waiting);
        await session.SetWaitingAsync(false);
        Assert.False(replacement.Snapshot.IsPaused);
        Assert.False(room.Requests.Last().Playback!.Waiting);
        await session.SetWaitingAsync(true);
        Assert.True(replacement.Snapshot.IsPaused);
        await session.PlaybackAsync(paused: false);
        Assert.False(room.Requests.Last().Playback!.Waiting);
        Assert.False(replacement.Snapshot.IsPaused);
    }

    [Fact]
    public async Task TransferringHostDuringWaitPreservesSeatAndHandsOverExclusiveControl()
    {
        var room = new Room(true) { HostOnly = false };
        using var original = new Player();
        await using var session = room.Service.Open(Episode, original);
        await session.CreateAsync();
        var seat = session.Snapshot!.MemberId!.Value;
        var guest = session.Snapshot.Members.Single(m => m.Id != seat);
        await Assert.ThrowsAsync<PartyException>(() => session.TransferHostAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<PartyException>(() => session.TransferHostAsync(seat));
        await session.SetWaitingAsync(true);
        await session.TransferHostAsync(guest.Id);
        Assert.Equal(guest.Id, room.Requests.Last().TransferTo);
        Assert.Equal(seat, session.Snapshot.MemberId);
        Assert.False(session.Snapshot.IsHost);
        Assert.False(session.CanControl);
        await Assert.ThrowsAsync<PartyException>(() => session.TransferHostAsync(guest.Id));
        await Assert.ThrowsAsync<PartyException>(() => session.AdvanceEpisodeAsync(room.Media with { Episode = 3 }));
        await Assert.ThrowsAsync<PartyException>(() => session.SetWaitingAsync(false));
        await Assert.ThrowsAsync<PartyException>(() => session.PlaybackAsync(false));
        Assert.Equal(3, room.Requests.Count);
        room.Waiting = false;
        await session.RefreshAsync();
        Assert.True(session.CanControl);
        await Assert.ThrowsAsync<PartyException>(() => session.SetWaitingAsync(true));
    }

    [Fact]
    public async Task ACompanionKeepsItsSeatWithoutBeingAskedToLoadTheNextEpisode()
    {
        var room = new Room(false);
        await using var session = room.Service.Open();
        await session.JoinAsync("ABC234");
        var seat = session.Snapshot!.MemberId!.Value;
        room.Media = room.Media with { Episode = 3 };
        room.Waiting = true;
        await session.RefreshAsync();
        Assert.False(session.NeedsEpisodeSource);
        Assert.Equal(PartyReadiness.Companion, session.Readiness(seat));
        using var player = new Player();
        Assert.False(session.TryResumePlayer(Episode with { EpisodeNumber = 3 }, player));
        Assert.Equal(1, session.ReadyCount);
    }

    private sealed class Room(bool hosting) : IPartyRemote, IPartyVoiceRemote
    {
        private readonly Guid id = Guid.NewGuid();
        private readonly PartyMember host = new(Guid.NewGuid(), "Host");
        private readonly PartyMember guest = new(Guid.NewGuid(), "Guest");
        public PartyMedia Media { get; set; } = PartyMedia.From(Episode)!;
        public long Position { get; set; }
        public bool Waiting { get; set; }
        public bool HostOnly { get; init; } = true;
        private Guid? transferred;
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
            if (request.Action == RoomAction.AdvanceEpisode) Media = request.Media!;
            if (request.Action == RoomAction.TransferHost) transferred = request.TransferTo;
            if (request.Playback is { } update)
            {
                Position = update.PositionMs;
                Waiting = update.Waiting;
            }
            var playback = new PartyPlayback(Requests.Count, request.Playback?.Paused ?? true, Position,
                now, host.Id, Media.Key, Waiting: Waiting);
            var state = new PartyRoom(id, "ABC234", transferred ?? host.Id, HostOnly, Media, playback, 6);
            return new PartySnapshot(state, [host, guest], hosting ? host.Id : guest.Id, now);
        }

        public Task<PartyMessage[]> MessagesAsync(Guid room, string device, long after, CancellationToken ct) =>
            Task.FromResult(Array.Empty<PartyMessage>());
        public Task<PartyMessage> SendMessageAsync(Guid room, string device, string text, Guid clientId, CancellationToken ct) =>
            Task.FromResult(new PartyMessage(1, guest.Id, guest.DisplayName, text, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), true));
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
