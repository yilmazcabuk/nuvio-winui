using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

public interface IVideoPlayerFactory
{
    IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage);

    // Async decoders override this to apply audio and pause before the first frame.
    IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage, bool paused, double? volume)
    {
        var result = Create(source, start, originalLanguage);
        try
        {
            if (volume.HasValue) result.SetVolume(volume.Value);
            if (paused) result.SetPaused(true);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}

/// <summary>Owns one player from the initial resume lookup through its last checkpoint.</summary>
public sealed class PlaybackCoordinator
{
    private readonly PlaybackProgressService progress;
    private readonly IVideoPlayerFactory factory;
    private readonly SemaphoreSlim operations = new(1, 1);
    private readonly CancellationTokenSource closing = new();
    private readonly ResumePrompt? prompt;
    private readonly Lock closeGate = new();
    private Task? close;
    private bool remembered;
    private PlaybackSession? session;
    private IVideoPlayer? player;
    private long resumePositionMs;
    private (long Position, long Duration, bool Ended)? saved;
    private PlaybackProgress? checkpoint;
    private readonly Lock sampleGate = new();
    private PlaybackSnapshot? confirmed;
    private TimeSpan? continuation;

    public PlaybackCoordinator(PlaybackProgressService progress, IVideoPlayerFactory factory, ResumePrompt? prompt = null)
    {
        this.progress = progress;
        this.factory = factory;
        this.prompt = prompt;
    }

    public async Task<IVideoPlayer> OpenAsync(PlaybackRequest request, CancellationToken ct = default)
    {
        await operations.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(closing.IsCancellationRequested, this);
            if (player is not null) throw new InvalidOperationException("Playback is already open.");
            using var opening = CancellationTokenSource.CreateLinkedTokenSource(ct, closing.Token);
            // The room's synchronization command supplies the initial position and pause state.
            continuation = request.WaitForRoom ? null : request.Transition?.Position;
            var start = request.WaitForRoom ? TimeSpan.Zero : continuation ??
                TimeSpan.FromMilliseconds(await progress.ResumeAsync(request.Session, 0, opening.Token).ConfigureAwait(false));
            opening.Token.ThrowIfCancellationRequested();
            var created = factory.Create(request.Source, start, request.OriginalLanguage,
                request.WaitForRoom || request.Transition?.Paused == true, request.Transition?.Volume);
            try
            {
                opening.Token.ThrowIfCancellationRequested();
            }
            catch
            {
                await created.DisposeAsync().ConfigureAwait(false);
                throw;
            }
            session = request.Session;
            resumePositionMs = (long)start.TotalMilliseconds;
            player = created;
            return created;
        }
        finally
        {
            operations.Release();
        }
    }

    /// <summary>Remember a confirmed frame between checkpoints, including just before a decoder failure.</summary>
    public void Observe(PlaybackSnapshot state)
    {
        if (!state.CanReportProgress) return;
        lock (sampleGate) confirmed = state;
    }

    private PlaybackSnapshot? ConfirmedFrame(PlaybackSnapshot state)
    {
        lock (sampleGate)
        {
            if (state.CanReportProgress) confirmed = state;
            return confirmed;
        }
    }

    public PlaybackTransition? CaptureTransition(double lastAudibleVolume, bool? ambientOverride = null)
    {
        if (player == null || session == null || closing.IsCancellationRequested) return null;
        var current = player.Snapshot;
        var frame = ConfirmedFrame(current);
        var position = frame?.Position ?? continuation;
        // An ignored resume range must not turn an early startup failure into a rewind.
        if (frame is { HasUserSeek: false } sample && (long)sample.Position.TotalMilliseconds < resumePositionMs)
            position = TimeSpan.FromMilliseconds(resumePositionMs);
        var paused = current.Error == null ? current.IsPaused : frame?.IsPaused ?? current.IsPaused;
        return new(session, frame?.IsEnded == true ? null : position, paused && frame?.IsEnded != true,
            current.Volume, current.Volume > 0 ? current.Volume : lastAudibleVolume, ambientOverride);
    }

    /// <returns>True only when a new checkpoint was persisted.</returns>
    public async Task<bool> CheckpointAsync()
    {
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            return !closing.IsCancellationRequested && await SaveAsync().ConfigureAwait(false);
        }
        finally
        {
            operations.Release();
        }
    }

    public Task CloseAsync() => CloseAsync(exitingApp: false);

    /// <summary>Checkpoint the paused source before the shell takes control, even before the first timer tick.</summary>
    public async Task<ExternalPlayback?> PrepareHandoffAsync(PlaybackRequest request)
    {
        if (!ExternalPlayback.Available(request)) return null;
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            if (closing.IsCancellationRequested || session != request.Session) return null;
            await SaveAsync().ConfigureAwait(false);
            return await progress.HandoffAsync(session, checkpoint, closing.Token).ConfigureAwait(false);
        }
        finally { operations.Release(); }
    }

    public Task CloseAsync(bool exitingApp)
    {
        lock (closeGate) return close ??= CloseCoreAsync(exitingApp);
    }

    public bool SavedOnClose { get; private set; }

    private async Task CloseCoreAsync(bool exitingApp)
    {
        // Stop a pending lookup, but let an outstanding checkpoint finish before saving the last frame.
        closing.Cancel();
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            try
            {
                SavedOnClose = await SaveAsync(remember: exitingApp).ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    if (remembered && session != null && (!exitingApp || player?.Snapshot.Error != null))
                        await prompt!.RememberAsync(session, active: false).ConfigureAwait(false);
                }
                finally
                {
                    if (player is not null) await player.DisposeAsync().ConfigureAwait(false);
                }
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

    private async Task<bool> SaveAsync(bool remember = true)
    {
        if (player is null || session is null) return false;
        if (ConfirmedFrame(player.Snapshot) is not { } state) return false;
        var sample = (Position: (long)state.Position.TotalMilliseconds, Duration: (long)state.Duration.TotalMilliseconds,
            state.IsEnded);
        // A server may ignore the requested range and play from zero. Keep the durable
        // checkpoint until playback catches up or the viewer explicitly seeks elsewhere.
        if (saved == null && sample.Position < resumePositionMs && !state.HasUserSeek) return false;
        if (saved == sample || checkpoint?.IsCompleted == true &&
            PlaybackProgress.ReachedEnd(sample.Position, sample.Duration, sample.IsEnded))
            return false;
        var result = await progress.RecordCheckpointAsync(session, sample.Position, sample.Duration, sample.IsEnded,
            startsPlayback: saved is null && continuation == null).ConfigureAwait(false);
        // Only a persisted partial replay reopens completion tracking after EOF in the same player.
        if (result is null) return false;
        saved = sample;
        checkpoint = result;
        // Arm once, only after a durable checkpoint. Later ticks update the existing progress record.
        if (remember && !remembered && prompt != null)
        {
            await prompt.RememberAsync(session, active: true).ConfigureAwait(false);
            remembered = true;
        }
        return true;
    }
}
