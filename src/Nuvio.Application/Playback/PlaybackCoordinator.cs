using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

public interface IVideoPlayerFactory
{
    IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage);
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
            var resumeMs = request.WaitForRoom ? 0 :
                await progress.ResumeAsync(request.Session, 0, opening.Token).ConfigureAwait(false);
            opening.Token.ThrowIfCancellationRequested();
            var created = factory.Create(request.Source, TimeSpan.FromMilliseconds(resumeMs), request.OriginalLanguage);
            try
            {
                opening.Token.ThrowIfCancellationRequested();
                if (request.WaitForRoom) created.SetPaused(true);
            }
            catch
            {
                await created.DisposeAsync().ConfigureAwait(false);
                throw;
            }
            session = request.Session;
            resumePositionMs = resumeMs;
            player = created;
            return created;
        }
        finally
        {
            operations.Release();
        }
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
        var state = player.Snapshot;
        if (!state.IsReady || state.Error is not null) return false;
        var sample = (Position: (long)state.Position.TotalMilliseconds, Duration: (long)state.Duration.TotalMilliseconds,
            state.IsEnded);
        // A server may ignore the requested range and play from zero. Keep the durable
        // checkpoint until playback catches up or the viewer explicitly seeks elsewhere.
        if (saved == null && sample.Position < resumePositionMs && !state.HasUserSeek) return false;
        if (saved == sample || checkpoint?.IsCompleted == true &&
            PlaybackProgress.ReachedEnd(sample.Position, sample.Duration, sample.IsEnded))
            return false;
        var result = await progress.RecordCheckpointAsync(session, sample.Position, sample.Duration, sample.IsEnded,
            startsPlayback: saved is null).ConfigureAwait(false);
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
