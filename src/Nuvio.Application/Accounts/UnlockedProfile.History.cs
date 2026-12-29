using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Accounts;

public sealed partial class UnlockedProfile : IHistoryRemote
{
    public Task<HistoryCursors> GetHistoryCursorsAsync(int slot, CancellationToken ct) =>
        ReadAsync(slot, ct, () => Remote.GetHistoryCursorsAsync(slot, ct));

    public Task<HistorySnapshot<ProgressEntry>> ProgressSnapshotAsync(int slot, CancellationToken ct) =>
        ReadSnapshotAsync(slot, ct, () => Remote.ProgressSnapshotAsync(slot, ct));

    public Task<HistorySnapshot<WatchedItem>> WatchedSnapshotAsync(int slot, CancellationToken ct) =>
        ReadSnapshotAsync(slot, ct, () => Remote.WatchedSnapshotAsync(slot, ct));

    public Task<HistoryPage<ProgressEntry>> ProgressDeltasAsync(int slot, long since, int limit, CancellationToken ct) =>
        ReadPageAsync(slot, ct, () => Remote.ProgressDeltasAsync(slot, since, limit, ct));

    public Task<HistoryPage<WatchedItem>> WatchedDeltasAsync(int slot, long since, int limit, CancellationToken ct) =>
        ReadPageAsync(slot, ct, () => Remote.WatchedDeltasAsync(slot, since, limit, ct));

    public Task PushProgressAsync(int slot, IReadOnlyList<ProgressEntry> entries, CancellationToken ct) =>
        WriteAsync(slot, ct, () => Remote.PushProgressAsync(slot, entries, ct));

    public Task DeleteProgressAsync(int slot, string progressKey, CancellationToken ct) =>
        WriteAsync(slot, ct, () => Remote.DeleteProgressAsync(slot, progressKey, ct));

    public Task PushWatchedAsync(int slot, IReadOnlyList<WatchedItem> items, CancellationToken ct) =>
        WriteAsync(slot, ct, () => Remote.PushWatchedAsync(slot, items, ct));

    public Task DeleteWatchedAsync(int slot, IReadOnlyList<WatchedItem> items, CancellationToken ct) =>
        WriteAsync(slot, ct, () => Remote.DeleteWatchedAsync(slot, items, ct));

    private async Task<HistorySnapshot<T>> ReadSnapshotAsync<T>(
        int slot, CancellationToken ct, Func<Task<HistorySnapshot<T>>> read)
    {
        var snapshot = await ReadAsync(slot, ct, read).ConfigureAwait(false);
        await VerifyOwnerAsync(slot, ct).ConfigureAwait(false);
        return snapshot;
    }

    private async Task<HistoryPage<T>> ReadPageAsync<T>(
        int slot, CancellationToken ct, Func<Task<HistoryPage<T>>> read)
    {
        var page = await ReadAsync(slot, ct, read).ConfigureAwait(false);
        if (page.Events.Count > 0) await VerifyOwnerAsync(slot, ct).ConfigureAwait(false);
        return page;
    }
}
