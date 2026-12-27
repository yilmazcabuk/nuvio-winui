using Nuvio.Domain.Playback;
using Nuvio.Domain.Tracking;

namespace Nuvio.Application.Tracking;

/// <summary>Processes transitions only. Each selected provider drains independently of playback and other providers.</summary>
public sealed class TrackingPlayback : IAsyncDisposable
{
    private readonly Lock gate = new();
    private readonly TrackingService service;
    private readonly TrackingTitle title;
    private readonly Dictionary<Guid, Task> sends;
    private readonly CancellationTokenSource closing = new();
    private bool started, paused, stopped, seeking;
    private double progress;

    internal TrackingPlayback(TrackingService service, PlaybackSession session)
    {
        this.service = service;
        title = new(TrackingTitle.ExternalId(session.ParentMetaId) ?? "", session.Title,
            session.SeasonNumber.HasValue, session.SeasonNumber, session.EpisodeNumber);
        sends = service.ReportTargets(session).ToDictionary(id => id, _ => Task.CompletedTask);
    }

    public void Update(long positionMs, long durationMs, bool isPaused, bool ended)
    {
        lock (gate)
        {
            if (stopped || sends.Count == 0 || durationMs <= 0 || positionMs < 0) return;
            progress = Math.Clamp(positionMs * 100d / durationMs, 0, 100);
            if (ended)
            {
                if (started) Report(TrackingAction.Stop);
                stopped = true;
                return;
            }
            if (!started && isPaused) return;
            if (!started || paused && !isPaused) Report(TrackingAction.Start);
            else if (!paused && isPaused) Report(TrackingAction.Pause);
            else if (seeking && !isPaused) Report(TrackingAction.Start, true);
            seeking = false;
            started = true;
            paused = isPaused;
        }
    }

    public void Seek()
    {
        lock (gate)
        {
            if (!started || stopped || paused || seeking) return;
            Report(TrackingAction.Stop, true);
            seeking = true;
        }
    }

    private void Report(TrackingAction action, bool seek = false)
    {
        foreach (var id in sends.Keys)
            sends[id] = AfterAsync(sends[id], id, action, progress, seek);
    }

    private async Task AfterAsync(Task previous, Guid id, TrackingAction action, double percent, bool seek)
    {
        await previous.ConfigureAwait(false);
        try { await service.ReportAsync(id, title, action, percent, seek, closing.Token).ConfigureAwait(false); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Scrobbles are transient. Replaying an uncertain stop could double-count a watch.
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task finished;
        lock (gate)
        {
            if (started && !stopped) Report(TrackingAction.Stop);
            stopped = true;
            finished = Task.WhenAll(sends.Values);
        }
        try { await finished.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (TimeoutException) { closing.Cancel(); }
    }
}
