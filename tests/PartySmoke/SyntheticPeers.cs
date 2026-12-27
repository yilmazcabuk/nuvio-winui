using System.Runtime.CompilerServices;
using Nuvio.Application.Party;
using Nuvio.Application.Player;

internal sealed class InterruptHeartbeat(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    public bool DropNext { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (DropNext && request.RequestUri!.AbsolutePath.EndsWith("/heartbeat", StringComparison.Ordinal))
        {
            DropNext = false;
            throw new HttpRequestException();
        }
        return base.SendAsync(request, ct);
    }
}

internal sealed class SyntheticPlayer : IVideoPlayer
{
    public int Width => 1;
    public int Height => 1;
    public PlaybackSnapshot Snapshot { get; private set; } =
        new(TimeSpan.Zero, TimeSpan.FromMinutes(10), true, true, false, 1, null);
    public bool TryCopyFrame(Span<byte> destination) => false;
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
