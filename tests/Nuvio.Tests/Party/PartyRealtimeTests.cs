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
        Assert.Equal([PartyReadiness.Ready], first.Sent);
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
        Assert.Equal(PartyReadiness.Ready, session.Readiness(remote.Host.Id));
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

    private sealed class Room : TimeProvider, IPartyRemote, IPartyRealtimeRemote, IPartyVoiceRemote
    {
        private readonly Guid id = Guid.NewGuid();
        public PartyMember Host { get; } = new(Guid.NewGuid(), "Host");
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
        private readonly PartyMedia media = new("movie", "tt1", "movie", "Film");

        public Room() => State = new(1, true, 0, Now, Host.Id, media.Key);

        public PartySession Open() => new PartyService(this, new("profile", 1, "Host", false),
            this, ct => ct.ThrowIfCancellationRequested(), _ => Task.CompletedTask, () => Audio)
            .Open(new PlaybackSession(1, "tt1", "video", "Film") { IsCatalog = true }, Player);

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
            return new(new(id, "ABC234", Host.Id, false, media, State, 6), [Host], Host.Id, Now);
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
        public List<PartyReadiness> Sent { get; } = [];
        public Task TrackAsync(PartyReadiness status, CancellationToken ct)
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
