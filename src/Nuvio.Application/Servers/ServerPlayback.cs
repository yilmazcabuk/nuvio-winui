using Nuvio.Application.Playback;
using Nuvio.Domain.Servers;

namespace Nuvio.Application.Servers;

/// <summary>Only send transport transitions and periodic progress. A stop is terminal, even on a late close.</summary>
public sealed class ServerPlayback : IAsyncDisposable
{
    private readonly Lock gate = new();
    private readonly TimeProvider clock;
    private readonly IServerStream stream;
    private readonly Func<ServerReport, CancellationToken, Task> send;
    private readonly CancellationTokenSource closing = new();
    private Task sequence = Task.CompletedTask;
    private Task? close;
    private DateTimeOffset previous;
    private long number, position, duration;
    private bool playing, paused, stopped, seek;
    public PlaybackRequest Request { get; }

    internal ServerPlayback(PlaybackRequest request, TimeProvider clock, IServerStream stream,
        Func<ServerReport, CancellationToken, Task> send)
    {
        Request = request;
        this.clock = clock;
        this.stream = stream;
        this.send = send;
    }

    public void Seek() { lock (gate) seek = true; }

    public void Update(long positionMs, long durationMs, bool isPaused, bool ended)
    {
        lock (gate)
        {
            if (stopped || positionMs < 0 || durationMs <= 0) return;
            position = Math.Min(positionMs, durationMs);
            duration = durationMs;
            if (ended) { Stop(); return; }
            if (!playing && isPaused) return;
            if (!playing) Queue(ServerEvent.Start);
            else if (isPaused != paused) Queue(isPaused ? ServerEvent.Pause : ServerEvent.Resume);
            else if (seek || !paused && clock.GetUtcNow() - previous >= TimeSpan.FromSeconds(10)) Queue(ServerEvent.Progress);
            playing = true;
            paused = isPaused;
            seek = false;
        }
    }

    private void Stop()
    {
        if (!stopped) Queue(ServerEvent.Stop);
        stopped = true;
    }

    private void Queue(ServerEvent kind)
    {
        previous = clock.GetUtcNow();
        var report = new ServerReport(kind, position, duration, kind == ServerEvent.Pause ||
            kind is ServerEvent.Stop or ServerEvent.Progress && paused, ++number);
        sequence = DispatchAsync(sequence, report);
    }

    private async Task DispatchAsync(Task before, ServerReport report)
    {
        await before.ConfigureAwait(false);
        try { await send(report, closing.Token).ConfigureAwait(false); }
        catch (Exception e) when (e is ServerException or OperationCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // An unreachable reporting endpoint cannot interrupt the player's media pipeline.
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (gate)
        {
            Stop();
            return new(close ??= FinishAsync());
        }
    }

    private async Task FinishAsync()
    {
        try { await sequence.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch (TimeoutException) { closing.Cancel(); }
        finally { await stream.DisposeAsync().ConfigureAwait(false); }
    }
}
