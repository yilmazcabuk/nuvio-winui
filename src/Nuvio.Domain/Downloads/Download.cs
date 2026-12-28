using Nuvio.Domain.Playback;

namespace Nuvio.Domain.Downloads;

public enum DownloadStatus { Queued, Downloading, Paused, Completed, Failed, Removing }
public enum DownloadKind { Direct, Torrent, Usenet }

/// <summary>Playback URLs are already validated at discovery. Playlists require segment handling we do not support.</summary>
public static class DirectDownload
{
    public static bool SupportsStream(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var path = uri.AbsolutePath;
        return !path.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase) &&
            !path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) &&
            !path.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase) &&
            !path.EndsWith(".ism", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed record Download(Guid Id, PlaybackSession Session, DownloadKind Kind,
    DownloadStatus Status = DownloadStatus.Queued, long Bytes = 0, long? Total = null,
    string? Error = null, string? CaptionLanguage = null)
{
    public bool CanResume => Status is DownloadStatus.Paused or DownloadStatus.Failed;
    public bool CanPause => Status is DownloadStatus.Queued or DownloadStatus.Downloading;
    public double Percent => Total is > 0 ? Math.Clamp(100d * Bytes / Total.Value, 0, 100) : 0;
}

public readonly record struct DownloadCheckpoint(long Bytes, long? Total, string? Validator = null)
{
    public bool Complete => Bytes > 0 && Bytes == Total;
}

// Partial bytes are only reusable for the same representation. Never splice a changed response.
public static class ResumeRules
{
    public static bool CanAppend(DownloadCheckpoint saved, long length, long? start, long? end,
        long? total, long? contentLength, string? validator) =>
        saved.Bytes > 0 && length >= saved.Bytes && !string.IsNullOrEmpty(saved.Validator) &&
        (validator == null || validator == saved.Validator) && start == saved.Bytes &&
        end >= start && total > end && end == total - 1 &&
        (saved.Total == null || saved.Total == total) &&
        (contentLength == null || contentLength == total - start);

    public static bool Transient(int status) => status is 408 or 429 or >= 500 and <= 599;
}
