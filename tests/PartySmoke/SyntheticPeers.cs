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
    private int played;
    public Guid Sender { get; private set; }
    public TaskCompletionSource FirstPacket { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Opened { get; private set; }
    public int Played => Volatile.Read(ref played);

    public async IAsyncEnumerable<byte[]> CaptureAsync([EnumeratorCancellation] CancellationToken ct)
    {
        Opened = true;
        while (true)
        {
            await Task.Delay(20, ct);
            yield return Enumerable.Repeat((byte)37, IPartyAudio.FrameBytes).ToArray();
        }
    }

    public void Play(Guid member, byte[] pcm)
    {
        if (pcm.Length != 640 || pcm.Any(b => b != 37)) throw new CheckFailed("Wrong PCM frame.");
        Sender = member;
        Interlocked.Increment(ref played);
        FirstPacket.TrySetResult();
    }

    public void Silence() { }
    public void Dispose() { }
}
