using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

/// <summary>Sync one account profile. A local checkpoint never needs a network connection or the upload lease.</summary>
public sealed class HistorySyncService(IHistoryStore store, int slot, IHistoryRemote remote)
{
    private const int Limit = 500;
    private readonly SemaphoreSlim sync = new(1, 1);

    public async Task<bool> SyncAsync(bool reconcile = false, CancellationToken ct = default)
    {
        await sync.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var lease = await store.AcquireSyncAsync(slot, ct).ConfigureAwait(false);
            var state = await store.ReadAsync(slot, ct).ConfigureAwait(false);
            var original = state.Cursors;
            var snapshot = reconcile || original == null || state.ReservedProgressKeys == null;
            if (snapshot) state = await SnapshotAsync(ct).ConfigureAwait(false);
            state = await PullAsync(state, ct).ConfigureAwait(false);
            if (state.Rows.Any(row => row.ProgressRevision != 0 || row.WatchedRevision != 0))
            {
                await PushAsync(ct).ConfigureAwait(false);
                // Never jump to an acknowledgement cursor. Another device may have written in between.
                state = await PullAsync(state, ct).ConfigureAwait(false);
            }
            return snapshot || original != state.Cursors;
        }
        catch (HistoryConflictException error) { throw new HistorySyncException(error.Message); }
        finally { sync.Release(); }
    }

    private async Task<HistoryState> SnapshotAsync(CancellationToken ct)
    {
        // Progress rows and their cursor are read separately by the native server.
        var start = await remote.GetHistoryCursorsAsync(slot, ct).ConfigureAwait(false);
        var progress = await remote.ProgressSnapshotAsync(slot, ct).ConfigureAwait(false);
        var watched = await remote.WatchedSnapshotAsync(slot, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (start.Progress < 0 || start.Watched < 0 || progress.Cursor < start.Progress || watched.Cursor < start.Watched)
            throw InvalidPage();
        return await store.EditAsync(slot, current =>
        {
            var merge = new HistoryMerge(current, slot);
            merge.ReplaceProgress(progress.Items);
            merge.ReplaceWatched(watched.Items);
            return merge.Finish(start);
        }, ct).ConfigureAwait(false);
    }

    private async Task<HistoryState> PullAsync(HistoryState state, CancellationToken ct)
    {
        state = await PagesAsync(state, remote.ProgressDeltasAsync, cursor => cursor.Progress,
            (cursor, next) => cursor with { Progress = next },
            (merge, item, deleted) => merge.ApplyProgress(item, deleted), ct).ConfigureAwait(false);
        return await PagesAsync(state, remote.WatchedDeltasAsync, cursor => cursor.Watched,
            (cursor, next) => cursor with { Watched = next },
            (merge, item, deleted) => merge.ApplyWatched(item, deleted), ct).ConfigureAwait(false);
    }

    private async Task<HistoryState> PagesAsync<T>(HistoryState state,
        Func<int, long, int, CancellationToken, Task<HistoryPage<T>>> read,
        Func<HistoryCursors, long> since, Func<HistoryCursors, long, HistoryCursors> advance,
        Action<HistoryMerge, T, bool> apply, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var cursor = since(state.Cursors!);
            var page = await read(slot, cursor, Limit, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (page.Events.Count > Limit || page.HasMore && page.Events.Count == 0) throw InvalidPage();
            foreach (var change in page.Events)
            {
                if (change.EventId <= cursor || change.Operation is not ("upsert" or "delete")) throw InvalidPage();
                cursor = change.EventId;
            }
            if (cursor != page.NextCursor) throw InvalidPage();
            if (page.Events.Count != 0)
            {
                state = await store.EditAsync(slot, current =>
                {
                    var merge = new HistoryMerge(current, slot);
                    foreach (var change in page.Events) apply(merge, change.Item, change.Operation == "delete");
                    return merge.Finish(advance(current.Cursors!, cursor));
                }, ct).ConfigureAwait(false);
            }
            if (!page.HasMore) return state;
        }
    }

    private async Task PushAsync(CancellationToken ct)
    {
        // Empty delta pages do not touch storage. Capture any edits made while awaiting those requests.
        var state = await store.ReadAsync(slot, ct).ConfigureAwait(false);
        state.CheckProgressOwnership();
        var latest = state;
        var progress = state.Rows.Where(row => row.ProgressRevision != 0).ToArray();
        var watches = state.Rows.Where(row => row.WatchedRevision != 0).ToArray();
        foreach (var batch in progress.Where(row => !row.RemovesProgress()).Chunk(Limit))
            await SendAsync(batch, false, rows => remote.PushProgressAsync(slot,
                rows.Select(r => r.AsProgress()).ToArray(), ct)).ConfigureAwait(false);
        foreach (var row in progress.Where(row => row.RemovesProgress()))
            await SendAsync([row], false, _ => remote.DeleteProgressAsync(slot, row.Value.ProgressKey, ct))
                .ConfigureAwait(false);
        foreach (var group in watches.GroupBy(row => row.Value.Watched == null))
        {
            foreach (var batch in group.Chunk(Limit))
                await SendAsync(batch, true, rows =>
                {
                    var items = rows.Select(r => r.AsWatched()).ToArray();
                    return group.Key ? remote.DeleteWatchedAsync(slot, items, ct) :
                        remote.PushWatchedAsync(slot, items, ct);
                }).ConfigureAwait(false);
        }

        async Task SendAsync(HistoryRow[] batch, bool watched, Func<HistoryRow[], Task> send)
        {
            ct.ThrowIfCancellationRequested();
            if (latest.Revision != state.Revision)
            {
                // An edit during an earlier batch may have canceled an unsent operation.
                long Revision(HistoryRow row) => watched ? row.WatchedRevision : row.ProgressRevision;
                var active = latest.Rows.Select(Revision).ToHashSet();
                batch = batch.Where(row => active.Contains(Revision(row))).ToArray();
                if (batch.Length == 0) return;
            }
            if (batch.Any(r => !r.CanUpload())) throw new HistorySyncException("Unsafe playback identity.");
            try { await send(batch).ConfigureAwait(false); }
            catch (HistoryBatchTooLargeException) when (batch.Length > 1)
            {
                var middle = batch.Length / 2;
                await SendAsync(batch[..middle], watched, send).ConfigureAwait(false);
                await SendAsync(batch[middle..], watched, send).ConfigureAwait(false);
                return;
            }
            ct.ThrowIfCancellationRequested();
            latest = await store.EditAsync(slot, current => current.Acknowledge(batch, watched), ct)
                .ConfigureAwait(false);
        }
    }

    private static HistorySyncException InvalidPage() => new("The server returned inconsistent playback history.");
}
