using Nuvio.Application.Playback;
using Nuvio.Application.Torrents;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Torrents;

namespace Nuvio.Application.Downloads;

public sealed partial class DownloadQueue
{
    private readonly SemaphoreSlim previews = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private ITorrentPlayback? preview;
    private ITorrentEngine Torrents => (ITorrentEngine)Engine(DownloadKind.Torrent);

    public Task<Guid> AddTorrentAsync(string title, TorrentSource source, bool allowSharing, CancellationToken ct = default)
    {
        if (!allowSharing) throw new DownloadException("Peer sharing requires consent.");
        return AddAsync(Standalone(title), Torrents.Encode(source), null, DownloadKind.Torrent, ct);
    }

    public async Task<PlaybackRequest> PreviewAsync(string title, TorrentSource source, bool allowSharing,
        CancellationToken ct = default)
    {
        if (!allowSharing || string.IsNullOrWhiteSpace(title))
            throw new DownloadException("Enter a title and confirm peer sharing.");
        using var opening = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
        await previews.WaitAsync(opening.Token).ConfigureAwait(false);
        try
        {
            if (preview != null) throw new DownloadException("Close the current stream first.");
            var stream = await Torrents.OpenAsync(source, opening.Token).ConfigureAwait(false);
            if (opening.IsCancellationRequested)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
                opening.Token.ThrowIfCancellationRequested();
            }
            preview = stream;
            return new PlaybackRequest(Standalone(title), stream.LocalUrl);
        }
        finally { previews.Release(); }
    }

    public async Task EndPreviewAsync()
    {
        await previews.WaitAsync().ConfigureAwait(false);
        try
        {
            var stream = preview;
            preview = null;
            if (stream != null) await stream.DisposeAsync().ConfigureAwait(false);
        }
        finally { previews.Release(); }
    }
}
