using Nuvio.Domain.Library;

namespace Nuvio.Domain.Torrents;

public sealed record TorrentSource(string Address, int? FileIndex = null, string? FileName = null, int? LoopbackPeer = null)
{
    public override string ToString() => "Torrent";

    // Use the original index from the torrent, including non-video files. Never silently
    // substitute another episode when the supplied selector no longer matches.
    public int Select(IReadOnlyList<TorrentFile> files)
    {
        if (FileIndex is int index)
            return index >= 0 && index < files.Count && files[index].Playable ? index : -1;
        if (!string.IsNullOrWhiteSpace(FileName))
        {
            var found = -1;
            for (var i = 0; i < files.Count; i++)
            {
                if (!files[i].Playable || !files[i].Name.Equals(FileName, StringComparison.OrdinalIgnoreCase)) continue;
                if (found != -1) return -1;
                found = i;
            }
            return found;
        }
        var largest = -1;
        for (int i = 0; i < files.Count; i++)
            if (files[i].Playable && (largest == -1 || files[i].Bytes > files[largest].Bytes)) largest = i;
        return largest;
    }
}

public sealed record TorrentFile(string Name, long Bytes)
{
    public bool Playable => Bytes > 0 && Name.LastIndexOf('.') is var separator && separator > 0 &&
        LocalVideo.Supports(Name[separator..]);
}
