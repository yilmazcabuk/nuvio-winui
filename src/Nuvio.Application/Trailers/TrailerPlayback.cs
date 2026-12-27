using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Domain.Metadata;

namespace Nuvio.Application.Trailers;

/// <summary>One preview per profile. No progress, tracking, party or resume services are involved.</summary>
public sealed class TrailerPlayback(IVideoPlayerFactory mutedFactory)
{
    private readonly SemaphoreSlim transition = new(1, 1);
    private IVideoPlayer? current;
    private long generation;

    public async Task<IVideoPlayer?> OpenAsync(Trailer clip, CancellationToken ct)
    {
        if (clip.Video == null) return null;
        var version = Interlocked.Increment(ref generation);
        await transition.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ReleaseAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (version != Volatile.Read(ref generation)) return null;
            current = mutedFactory.Create(clip.Video, TimeSpan.Zero, null);
            return current;
        }
        finally { transition.Release(); }
    }

    public async Task StopAsync()
    {
        Interlocked.Increment(ref generation);
        await transition.WaitAsync().ConfigureAwait(false);
        try { await ReleaseAsync().ConfigureAwait(false); }
        finally { transition.Release(); }
    }

    private async Task ReleaseAsync()
    {
        if (current is not { } player) return;
        current = null;
        await player.DisposeAsync().ConfigureAwait(false);
    }
}
