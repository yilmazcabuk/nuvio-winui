using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Nuvio.Application.Party;
using Nuvio.Application.Player;
using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Party;

public sealed class PartyRealtimeTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExitSilencesVoiceEvenWhileAnotherRequestOwnsTheRoom(bool end)
    {
        var remote = new Room();
        await using var session = remote.Open();
        await session.CreateAsync();
        await session.JoinVoiceAsync();
        var voice = session.Voice!;
        await voice.SetStateAsync(false, false);
        Assert.False(voice.Muted);
        Assert.True(remote.Audio.Capturing);

        remote.PauseHeartbeat = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var refresh = session.RefreshAsync();
        Assert.False(refresh.IsCompleted);
        var exit = session.LeaveAsync(end);
        Assert.False(exit.IsCompleted);
        Assert.Null(session.Voice);
        Assert.False(voice.Connected);
        Assert.True(voice.Muted);
        Assert.True(remote.Audio.Cancellation.IsCancellationRequested);
        remote.PauseHeartbeat.SetResult();
        await Task.WhenAll(refresh, exit);
        Assert.Null(session.Snapshot);
    }

    [Fact]
    public async Task BrokenSocketFallsBackToHeartbeatAndRetriesWithTheSameSeat()
    {
        var remote = new Room();
        await using var session = remote.Open();
        await session.CreateAsync();
        var first = remote.NextChannel;
        session.MaintainRealtime();
        Assert.True(session.RealtimeConnected);
        Assert.True(session.RefreshRequested);
        Assert.Equal([new PartyPresence(PartyReadiness.Paused, remote.State.MediaKey)], first.Sent);
        await session.RefreshAsync();
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.RealtimeChanged += _ => changed.TrySetResult();
        first.Input.Writer.Complete();
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(session.RealtimeConnected);
        Assert.True(session.RefreshRequested);
        Assert.True(session.CanControl);
        remote.State = remote.State with { Seq = 2, PositionMs = 44_000 };
        await session.RefreshAsync();
        Assert.Equal(TimeSpan.FromSeconds(44), remote.Player.Seeks.Single());
        session.MaintainRealtime();
        Assert.Single(remote.Seats);

        remote.NextChannel = new();
        remote.Now += 2000;
        session.MaintainRealtime();
        Assert.True(session.RealtimeConnected);
        Assert.Equal([remote.Host.Id, remote.Host.Id], remote.Seats);
        Assert.True(first.Disposed);
    }

    [Fact]
    public async Task ASeekInProgressIsNotRestartedByEachTickAndPersonalSpeedReturnsOnLeave()
    {
        var remote = new Room();
        remote.Player.SetRate(2);
        await using var session = remote.Open();
        await session.CreateAsync();
        Assert.Equal(1, remote.Player.Rate);
        remote.State = remote.State with { Seq = 2, PositionMs = 90_000 };
        await session.RefreshAsync();
        for (int i = 0; i < 8; ++i)
        {
            remote.Now += 250;
            session.Follow();
        }
        Assert.Equal([TimeSpan.FromSeconds(90)], remote.Player.Seeks);
        Assert.Equal(PartyReadiness.Buffering, session.Readiness(remote.Host.Id));
        remote.Now += 3100;
        session.Follow();
        Assert.Equal(2, remote.Player.Seeks.Count);
        remote.State = remote.State with { Seq = 3, PositionMs = 130_000 };
        await session.RefreshAsync();
        Assert.Equal(TimeSpan.FromSeconds(130), remote.Player.Seeks.Last());
        remote.Player.Complete();
        session.Follow(force: true);
        Assert.Equal(PartyReadiness.Paused, session.Readiness(remote.Host.Id));
        await session.LeaveAsync();
        Assert.Equal(2, remote.Player.Rate);
    }

    [Fact]
    public async Task LostEventsAndWrongEpisodesTriggerReconciliationWithoutSeeking()
    {
        var remote = new Room();
        await using var session = remote.Open();
        await session.CreateAsync();
        session.MaintainRealtime();
        await session.RefreshAsync();
        foreach (var invalid in new[]
        {
            remote.State with { Seq = 2, MediaKey = "movie|other||" },
            remote.State with { Seq = 3 },
            remote.State with { Seq = 2, MemberId = Guid.NewGuid() },
            remote.State with { Seq = 2, Rate = double.PositiveInfinity }
        })
        {
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Changed(string? _) => changed.TrySetResult();
            session.RealtimeChanged += Changed;
            remote.NextChannel.Input.Writer.TryWrite(new PartyUpdate.State(invalid with { PositionMs = 60_000 }));
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(2));
            session.RealtimeChanged -= Changed;
            Assert.True(session.RefreshRequested);
            Assert.Empty(remote.Player.Seeks);
            await session.RefreshAsync();
            Assert.False(session.RefreshRequested);
        }
    }

    [Fact]
    public async Task ReadinessRequiresTheCurrentEpisodeAndAConnectedPresentMember()
    {
        var remote = new Room();
        await using var session = remote.Open();
        await session.CreateAsync();
        session.MaintainRealtime();
        await session.RefreshAsync();
        Assert.False(session.AllReady);
        Assert.Equal(1, session.ReadyCount);
        var other = remote.Guest.Id;
        var key = remote.State.MediaKey;
        async Task SetPresenceAsync(PartyReadiness status, string? expected)
        {
            await PushAsync(session, remote, new PartyUpdate.Presence(
                new Dictionary<Guid, PartyPresence> { [other] = new(status, expected) }));
        }
        await SetPresenceAsync(PartyReadiness.Ready, "movie|previous||");
        Assert.Equal(PartyReadiness.Loading, session.Readiness(other));
        Assert.False(session.AllReady);
        await SetPresenceAsync(PartyReadiness.Ready, key);
        Assert.True(session.AllReady);
        Assert.Equal(2, session.ReadyCount);
        session.Away = true;
        session.MaintainRealtime();
        Assert.Equal(new PartyPresence(PartyReadiness.Away, key), remote.NextChannel.Sent.Last());
        Assert.False(session.AllReady);
        session.Away = false;
        foreach (var status in new[] { PartyReadiness.Away, PartyReadiness.Loading, PartyReadiness.Buffering,
                     PartyReadiness.Disconnected, PartyReadiness.Unknown })
        {
            await SetPresenceAsync(status, key);
            Assert.Equal(status, session.Readiness(other));
            Assert.False(session.AllReady);
        }
        await SetPresenceAsync(PartyReadiness.Companion, null);
        Assert.True(session.AllReady);
        session.Away = true;
        await session.LeaveAsync();
        Assert.False(session.Away);
        Assert.False(session.AllReady);
    }

    [Fact]
    public async Task UnchangedStatusIsRepublishedForTheNewEpisodeAndOldReadyEventsCannotReleaseTheWait()
    {
        var first = new PlaybackSession(1, "tt1", "host-id", "Series", 1, 1) { IsCatalog = true };
        var next = first with { EpisodeNumber = 2, VideoId = "viewer-id" };
        var remote = new Room(first);
        remote.State = remote.State with { Waiting = true };
        await using var session = remote.Open();
        await session.CreateAsync();
        session.MaintainRealtime();
        var one = remote.State.MediaKey;
        var guest = remote.Guest.Id;
        async Task ReadyAsync(string? key) => await PushAsync(session, remote,
            new PartyUpdate.Presence(new Dictionary<Guid, PartyPresence> { [guest] = new(PartyReadiness.Ready, key) }));
        await ReadyAsync(one);
        Assert.True(session.AllReady);
        remote.Media = PartyMedia.From(next)!;
        remote.State = remote.State with { Seq = 2, MediaKey = remote.Media.Key };
        await session.RefreshAsync();
        using var replacement = new DelayedPlayer();
        Assert.True(session.TryResumePlayer(next, replacement));
        session.MaintainRealtime();
        Assert.Equal([new PartyPresence(PartyReadiness.Ready, one),
            new PartyPresence(PartyReadiness.Ready, remote.Media.Key)], remote.NextChannel.Sent);
        Assert.False(session.AllReady);
        await ReadyAsync(one);
        Assert.False(session.AllReady);
        await ReadyAsync(null);
        Assert.False(session.AllReady);
        await ReadyAsync(remote.Media.Key);
        Assert.True(session.AllReady);
    }

    [Fact]
    public async Task ReactionsAreEphemeralRateLimitedPerMemberAndIgnoreForeignSeats()
    {
        var remote = new Room();
        await using var session = remote.Open();
        await session.CreateAsync();
        var received = new List<(Guid, PartyReaction)>();
        session.ReactionReceived += (id, kind) => received.Add((id, kind));
        await Assert.ThrowsAsync<PartyException>(() => session.SendReactionAsync(PartyReaction.Heart));
        session.MaintainRealtime();
        await session.RefreshAsync();
        var room = session.Snapshot;
        var socket = remote.NextChannel;
        await Assert.ThrowsAsync<PartyException>(() => session.SendReactionAsync((PartyReaction)100));
        await session.SendReactionAsync(PartyReaction.Heart);
        await session.SendReactionAsync(PartyReaction.Wow);
        Assert.Equal([PartyReaction.Heart], socket.Reactions);
        var local = remote.Host.Id;
        var other = remote.Guest.Id;
        socket.Input.Writer.TryWrite(new PartyUpdate.Reaction(local, PartyReaction.Heart));
        socket.Input.Writer.TryWrite(new PartyUpdate.Reaction(other, (PartyReaction)99));
        socket.Input.Writer.TryWrite(new PartyUpdate.Reaction(Guid.NewGuid(), PartyReaction.Fire));
        socket.Input.Writer.TryWrite(new PartyUpdate.Reaction(other, PartyReaction.Clap));
        socket.Input.Writer.TryWrite(new PartyUpdate.Reaction(other, PartyReaction.Sad));
        await PushAsync(session, remote, new PartyUpdate.Refresh());
        Assert.Equal([(local, PartyReaction.Heart), (other, PartyReaction.Clap)], received);
        remote.Now += 1000;
        await session.SendReactionAsync(PartyReaction.Laugh);
        Assert.Equal([PartyReaction.Heart, PartyReaction.Laugh], socket.Reactions);
        Assert.Equal((local, PartyReaction.Laugh), received.Last());
        Assert.Same(room, session.Snapshot);
        Assert.Empty(session.Chat);
    }

    [Fact]
    public async Task AStoppedConnectionCannotEchoAReactionAfterLeaving()
    {
        var remote = new Room();
        await using var session = remote.Open();
        await session.CreateAsync();
        session.MaintainRealtime();
        int count = 0;
        session.ReactionReceived += (_, _) => count++;
        var sent = remote.NextChannel.PauseReaction = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = session.SendReactionAsync(PartyReaction.Fire);
        Assert.False(pending.IsCompleted);
        await session.LeaveAsync().WaitAsync(TimeSpan.FromSeconds(2));
        sent.SetResult();
        await pending;
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task AMemberCannotReleaseAHostWaitByPublishingASocketState()
    {
        var remote = new Room();
        remote.State = remote.State with { Waiting = true };
        await using var session = remote.Open();
        await session.CreateAsync();
        session.MaintainRealtime();
        await session.RefreshAsync();
        var play = remote.State with { Waiting = false, Paused = false, MemberId = remote.Guest.Id, Seq = 2 };
        await PushAsync(session, remote, new PartyUpdate.State(play));
        Assert.True(session.RefreshRequested);
        Assert.True(remote.Player.Snapshot.IsPaused);
        Assert.True(session.Snapshot!.Party!.Playback!.Waiting);
        await PushAsync(session, remote, new PartyUpdate.State(play with { MemberId = remote.Host.Id }));
        Assert.False(remote.Player.Snapshot.IsPaused);
        Assert.False(session.Snapshot.Party.Playback.Waiting);
    }

    private static async Task PushAsync(PartySession session, Room remote, PartyUpdate update)
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(string? _) => changed.TrySetResult();
        session.RealtimeChanged += Changed;
        remote.NextChannel.Input.Writer.TryWrite(update);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        session.RealtimeChanged -= Changed;
    }

    private sealed class Room : TimeProvider, IPartyRemote, IPartyRealtimeRemote, IPartyVoiceRemote
    {
        private readonly Guid id = Guid.NewGuid();
        public PartyMember Host { get; } = new(Guid.NewGuid(), "Host");
        public PartyMember Guest { get; } = new(Guid.NewGuid(), "Guest");
        public long Now { get; set; } = 1_800_000_000_000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Now);
        public bool PartiesEnabled => true;
        public bool VoiceEnabled => true;
        public RoomChannel NextChannel { get; set; } = new();
        public List<Guid> Seats { get; } = [];
        public DelayedPlayer Player { get; } = new();
        public Microphone Audio { get; } = new();
        public TaskCompletionSource? PauseHeartbeat { get; set; }
        public PartyPlayback State { get; set; }
        private readonly PlaybackSession playback;
        public PartyMedia Media { get; set; }

        public Room(PlaybackSession? playback = null)
        {
            this.playback = playback ?? new PlaybackSession(1, "tt1", "video", "Film") { IsCatalog = true };
            Media = PartyMedia.From(this.playback)!;
            State = new(1, true, 0, Now, Host.Id, Media.Key);
        }

        public PartySession Open() => new PartyService(this, new("profile", 1, "Host", false),
            this, ct => ct.ThrowIfCancellationRequested(), _ => Task.CompletedTask, () => Audio)
            .Open(playback, Player);

        public Task<IPartyChannel> ConnectPartyAsync(Guid room, Guid seat, CancellationToken ct)
        {
            Seats.Add(seat);
            return Task.FromResult<IPartyChannel>(NextChannel);
        }

        public Task<IVoiceChannel> ConnectVoiceAsync(Guid room, Guid seat, CancellationToken ct) =>
            Task.FromResult<IVoiceChannel>(Audio);

        public async Task<PartySnapshot> UpdateRoomAsync(RoomRequest request, CancellationToken ct)
        {
            if (request.Action == RoomAction.Heartbeat && PauseHeartbeat != null)
                await PauseHeartbeat.Task.WaitAsync(ct);
            return new(new(id, "ABC234", Host.Id, false, Media, State, 6), [Host, Guest], Host.Id, Now);
        }

        public Task<long> ClockAsync(CancellationToken ct) => Task.FromResult(Now);
        public Task<PartyMessage[]> MessagesAsync(Guid room, string device, long after, CancellationToken ct) =>
            Task.FromResult(Array.Empty<PartyMessage>());
        public Task<PartyPreview> PreviewAsync(string code, CancellationToken ct) => throw new NotSupportedException();
        public Task<PartyMessage> SendMessageAsync(Guid room, string device, string text, Guid clientId, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class RoomChannel : IPartyChannel
    {
        public bool Disposed { get; private set; }
        public Channel<PartyUpdate> Input { get; } = Channel.CreateUnbounded<PartyUpdate>();
        public List<PartyPresence> Sent { get; } = [];
        public List<PartyReaction> Reactions { get; } = [];
        public TaskCompletionSource? PauseReaction { get; set; }
        public Task ReactAsync(PartyReaction reaction, CancellationToken ct)
        {
            Reactions.Add(reaction);
            return PauseReaction?.Task ?? Task.CompletedTask;
        }
        public Task TrackAsync(PartyPresence status, CancellationToken ct)
        {
            Sent.Add(status);
            return Task.CompletedTask;
        }
        public async Task<PartyUpdate> ReceiveAsync(CancellationToken ct)
        {
            try { return await Input.Reader.ReadAsync(ct); }
            catch (ChannelClosedException) { throw new PartyException("Offline"); }
        }
        public void Dispose() => Disposed = true;
    }

    private sealed class DelayedPlayer : IVideoPlayer, IPartyRatePlayer
    {
        public PlaybackSnapshot Snapshot { get; private set; } =
            new(TimeSpan.Zero, TimeSpan.FromMinutes(5), true, true, false, 1, null);
        public double Rate { get; private set; } = 1;
        public List<TimeSpan> Seeks { get; } = [];
        public int Width => 1;
        public int Height => 1;
        public bool TryCopyFrame(Span<byte> destination) => false;
        public void SetPaused(bool paused) => Snapshot = Snapshot with { IsPaused = paused };
        public void SetRate(double value) => Rate = value;
        public void Seek(TimeSpan position) => Seeks.Add(position);
        public void Complete() => Snapshot = Snapshot with { Position = Seeks.Last(), LastSeek = new(1, Seeks.Last(), true) };
        public void SetVolume(double volume) { }
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Microphone : IPartyAudio, IVoiceChannel
    {
        public bool Capturing { get; private set; }
        public CancellationToken Cancellation { get; private set; }
        public async IAsyncEnumerable<byte[]> CaptureAsync([EnumeratorCancellation] CancellationToken ct)
        {
            Capturing = true;
            Cancellation = ct;
            await Task.Delay(Timeout.Infinite, ct);
            yield break;
        }
        public void Play(Guid member, byte[] pcm) { }
        public void Silence() { }
        public void Dispose() { }
        public Task StateAsync(bool muted, bool deafened, bool speaking, CancellationToken ct) => Task.CompletedTask;
        public Task SendAsync(byte[] pcm, CancellationToken ct) => throw new NotSupportedException();
        public async Task<VoicePacket> ReceiveAsync(CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new NotSupportedException();
        }
    }
}
