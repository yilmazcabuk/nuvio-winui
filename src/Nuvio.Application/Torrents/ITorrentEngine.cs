using Nuvio.Application.Downloads;
using Nuvio.Domain.Torrents;

namespace Nuvio.Application.Torrents;

public interface ITorrentEngine : IDownloadEngine
{
    string Encode(TorrentSource source);
    Task<ITorrentPlayback> OpenAsync(TorrentSource source, CancellationToken ct);
}

public interface ITorrentPlayback : IAsyncDisposable
{
    string LocalUrl { get; }
}
