using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Accounts;

public partial interface IAccountConnection
{
    IHistoryRemote History { get; }
}

public sealed partial class UnlockedProfile : IHistoryRemote
{
    public Task<HistoryCursors> GetHistoryCursorsAsync(int slot, CancellationToken ct) =>
        ReadAsync(slot, ct, () => connection.History.GetHistoryCursorsAsync(slot, ct));

    public Task<HistorySnapshot<ProgressEntry>> ProgressSnapshotAsync(int slot, CancellationToken ct) =>
        ReadSnapshotAsync(slot, ct, () => connection.History.ProgressSnapshotAsync(slot, ct));

    public Task<HistorySnapshot<WatchedItem>> WatchedSnapshotAsync(int slot, CancellationToken ct) =>
        ReadSnapshotAsync(slot, ct, () => connection.History.WatchedSnapshotAsync(slot, ct));

    public Task<HistoryPage<ProgressEntry>> ProgressDeltasAsync(int slot, long since, int limit, CancellationToken ct) =>
        ReadPageAsync(slot, ct, () => connection.History.ProgressDeltasAsync(slot, since, limit, ct));

    public Task<HistoryPage<WatchedItem>> WatchedDeltasAsync(int slot, long since, int limit, CancellationToken ct) =>
        ReadPageAsync(slot, ct, () => connection.History.WatchedDeltasAsync(slot, since, limit, ct));

    public Task PushProgressAsync(int slot, IReadOnlyList<ProgressEntry> entries, CancellationToken ct) =>
        WriteHistoryAsync(slot, ct, () => connection.History.PushProgressAsync(slot, entries, ct));

    public Task DeleteProgressAsync(int slot, string progressKey, CancellationToken ct) =>
        WriteHistoryAsync(slot, ct, () => connection.History.DeleteProgressAsync(slot, progressKey, ct));

    public Task PushWatchedAsync(int slot, IReadOnlyList<WatchedItem> items, CancellationToken ct) =>
        WriteHistoryAsync(slot, ct, () => connection.History.PushWatchedAsync(slot, items, ct));

    public Task DeleteWatchedAsync(int slot, IReadOnlyList<WatchedItem> items, CancellationToken ct) =>
        WriteHistoryAsync(slot, ct, () => connection.History.DeleteWatchedAsync(slot, items, ct));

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

    private async Task WriteHistoryAsync(int slot, CancellationToken ct, Func<Task> write)
    {
        await VerifyOwnerAsync(slot, ct).ConfigureAwait(false);
        await write().ConfigureAwait(false);
        Check(slot, ct);
    }
}
