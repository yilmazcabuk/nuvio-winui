using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Nuvio.Application.Party;
using Nuvio.Application.Player;

internal sealed class InterruptHeartbeat(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    public bool DropNext { get; set; }
    public bool FailChat { get; set; }
    public bool HoldExit { get; set; }
    public TaskCompletionSource ExitStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource ReleaseExit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (FailChat && path.EndsWith("/messages", StringComparison.Ordinal))
        {
            FailChat = false;
            return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
        }
        if (HoldExit && path.EndsWith("/end", StringComparison.Ordinal))
        {
            ExitStarted.TrySetResult();
            await ReleaseExit.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        }
        if (DropNext && request.RequestUri!.AbsolutePath.EndsWith("/heartbeat", StringComparison.Ordinal))
        {
            DropNext = false;
            throw new HttpRequestException();
        }
        return await base.SendAsync(request, ct);
    }
}

internal sealed class SyntheticPlayer : IVideoPlayer
{
    public int Width => 1;
    public int Height => 1;
    public PlaybackSnapshot Snapshot { get; private set; } =
        new(TimeSpan.Zero, TimeSpan.FromMinutes(10), true, true, false, 1, null);
    public bool TryCopyFrame(Span<byte> destination) => false;
    public void Buffer(bool value) => Snapshot = Snapshot with { IsBuffering = value };
    public void SetPaused(bool paused) => Snapshot = Snapshot with { IsPaused = paused };
    public void Seek(TimeSpan position) => Snapshot = Snapshot with { Position = position };
    public void SetVolume(double volume) { }
    public void Dispose() { }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class SyntheticAudio : IPartyAudio
{
    private static readonly byte[] Tone = CreateTone();
    private static readonly byte[] SilenceFrame = new byte[IPartyAudio.FrameBytes];
    private int played;
    public volatile bool Quiet;
    public Guid Sender { get; private set; }
    public TaskCompletionSource FirstPacket { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Opened { get; private set; }
    public int Played => Volatile.Read(ref played);

    private static byte[] CreateTone()
    {
        var pcm = new byte[IPartyAudio.FrameBytes];
        for (int i = 0; i < pcm.Length; i += sizeof(short))
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i), (short)(i % 64 < 32 ? 3000 : -3000));
        return pcm;
    }

    public async IAsyncEnumerable<byte[]> CaptureAsync([EnumeratorCancellation] CancellationToken ct)
    {
        Opened = true;
        while (true)
        {
            await Task.Delay(20, ct);
            yield return Quiet ? SilenceFrame : Tone;
        }
    }

    public void Play(Guid member, byte[] pcm)
    {
        if (!pcm.AsSpan().SequenceEqual(Tone) && !pcm.AsSpan().SequenceEqual(SilenceFrame))
            throw new CheckFailed("Wrong PCM frame.");
        Sender = member;
        Interlocked.Increment(ref played);
        FirstPacket.TrySetResult();
    }

    public void Silence() { }
    public void Dispose() { }
}
