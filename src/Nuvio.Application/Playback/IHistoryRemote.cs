using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

public class HistorySyncException(string message) : Exception(message);
public sealed class HistoryBatchTooLargeException() : HistorySyncException("The playback history upload is too large.");

/// <summary>One unlocked profile. Each write accepts one native batch of up to 500 records.</summary>
public interface IHistoryRemote
{
    Task<HistoryCursors> GetHistoryCursorsAsync(int slot, CancellationToken ct);
    Task<HistorySnapshot<ProgressEntry>> ProgressSnapshotAsync(int slot, CancellationToken ct);
    Task<HistorySnapshot<WatchedItem>> WatchedSnapshotAsync(int slot, CancellationToken ct);
    Task<HistoryPage<ProgressEntry>> ProgressDeltasAsync(int slot, long since, int limit, CancellationToken ct);
    Task<HistoryPage<WatchedItem>> WatchedDeltasAsync(int slot, long since, int limit, CancellationToken ct);
    Task PushProgressAsync(int slot, IReadOnlyList<ProgressEntry> entries, CancellationToken ct);
    Task DeleteProgressAsync(int slot, string progressKey, CancellationToken ct);
    Task PushWatchedAsync(int slot, IReadOnlyList<WatchedItem> items, CancellationToken ct);
    Task DeleteWatchedAsync(int slot, IReadOnlyList<WatchedItem> items, CancellationToken ct);
}
