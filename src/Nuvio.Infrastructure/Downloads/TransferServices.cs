using Nuvio.Application.Downloads;
using Nuvio.Infrastructure.Torrents;
using Nuvio.Infrastructure.Usenet;

namespace Nuvio.Infrastructure.Downloads;

public static class TransferServices
{
    public static DownloadQueue Create(string directory, int slot, Func<byte[], byte[]> protect,
        Func<byte[], byte[]> unprotect, HttpMessageHandler? handler = null)
    {
        var files = new DownloadFiles(directory, slot);
        return new DownloadQueue(slot, new DownloadStore(files, slot, protect, unprotect),
            new DirectTransfer(files, handler), new TorrentEngine(files.Root), new UsenetEngine(files));
    }
}
