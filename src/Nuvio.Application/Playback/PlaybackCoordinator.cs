using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

public interface IVideoPlayerFactory
{
    IVideoPlayer Create(string source, TimeSpan start);
}

/// <summary>Owns one player from the initial resume lookup through its last checkpoint.</summary>
public sealed class PlaybackCoordinator
{
    private readonly PlaybackProgressService progress;
    private readonly IVideoPlayerFactory factory;
    private readonly SemaphoreSlim operations = new(1, 1);
    private readonly CancellationTokenSource closing = new();
    private readonly Lazy<Task> close;
    private PlaybackSession? session;
    private IVideoPlayer? player;
    private (long Position, long Duration, bool Ended)? saved;
    private bool completed;

    public PlaybackCoordinator(PlaybackProgressService progress, IVideoPlayerFactory factory)
    {
        this.progress = progress;
        this.factory = factory;
        close = new(CloseCoreAsync);
    }

    public async Task<IVideoPlayer> OpenAsync(PlaybackRequest request, CancellationToken ct = default)
    {
        await operations.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(closing.IsCancellationRequested, this);
            if (player is not null) throw new InvalidOperationException("Playback is already open.");
            using var opening = CancellationTokenSource.CreateLinkedTokenSource(ct, closing.Token);
            var resumeMs = await progress.ResumeAsync(request.Session, 0, opening.Token).ConfigureAwait(false);
            opening.Token.ThrowIfCancellationRequested();
            var created = factory.Create(request.Source, TimeSpan.FromMilliseconds(resumeMs));
            if (opening.IsCancellationRequested)
            {
                await created.DisposeAsync().ConfigureAwait(false);
                opening.Token.ThrowIfCancellationRequested();
            }
            session = request.Session;
            player = created;
            return created;
        }
        finally
        {
            operations.Release();
        }
    }

    public async Task CheckpointAsync()
    {
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!closing.IsCancellationRequested) await SaveAsync().ConfigureAwait(false);
        }
        finally
        {
            operations.Release();
        }
    }

    public Task CloseAsync() => close.Value;

    private async Task CloseCoreAsync()
    {
        // Stop a pending lookup, but let an outstanding checkpoint finish before saving the last frame.
        closing.Cancel();
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            try
            {
                await SaveAsync().ConfigureAwait(false);
            }
            finally
            {
                if (player is not null) await player.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            player = null;
            session = null;
            closing.Dispose();
            operations.Release();
        }
    }

    private async Task SaveAsync()
    {
        if (player is null || session is null || completed) return;
        var state = player.Snapshot;
        if (!state.IsReady || state.Error is not null) return;
        var sample = (Position: (long)state.Position.TotalMilliseconds, Duration: (long)state.Duration.TotalMilliseconds,
            state.IsEnded);
        if (saved == sample) return;
        var result = await progress.RecordAsync(session, sample.Position, sample.Duration, sample.IsEnded).ConfigureAwait(false);
        // Retry failed writes. A paused frame, end-of-file callback and close can all report the same progress.
        saved = sample;
        completed = result?.IsCompleted == true;
    }
}
