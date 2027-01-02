using Nuvio.Domain.Downloads;

namespace Nuvio.Application.Downloads;

public enum DownloadInput { DirectLink, TorrentLink, NewsServer, NzbLinks }

public sealed class DownloadException(string message, DownloadInput? input = null) : Exception(message)
{
    public DownloadInput? Input { get; } = input;
}

// The persisted record includes secrets. Only its Item is published in the downloads list.
public sealed record DownloadRecord(Download Item, string Source, string? OriginalLanguage = null,
    string? Validator = null)
{
    public override string ToString() => Item.Id.ToString();
}

public interface IDownloadStore : IDisposable
{
    string GetFolder();
    Task<DownloadRecord[]> OpenAsync(CancellationToken ct);
    Task SaveAsync(DownloadRecord[] records, CancellationToken ct);
    Task DeleteAsync(Guid id);
    Task<string?> PlaybackPathAsync(Download item, CancellationToken ct);
}

public interface IDownloadEngine : IDisposable
{
    DownloadKind Kind { get; }
    void Validate(string source);
    Task<long> TransferAsync(DownloadRecord record, Func<DownloadCheckpoint, Task> checkpoint, CancellationToken ct);
}

public interface ICaptionDownloader
{
    Task SaveAsync(Guid id, string url, string language, CancellationToken ct);
}
