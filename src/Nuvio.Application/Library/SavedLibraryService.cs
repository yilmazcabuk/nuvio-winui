using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;

namespace Nuvio.Application.Library;

/// <summary>Edits always commit locally. Only an explicit sync can contact the selected account.</summary>
public sealed class SavedLibraryService(
    ISavedLibraryStore store, int slot, TimeProvider clock, ILibraryRemote? remote = null)
{
    private const int BatchSize = 500;
    private readonly SemaphoreSlim syncing = new(1, 1);

    public async Task<IReadOnlyList<LibraryTitle>> ListAsync(CancellationToken ct = default)
    {
        var state = await store.ReadAsync(slot, ct).ConfigureAwait(false);
        return state.Items.Values.OrderByDescending(item => item.AddedAt).ToArray();
    }

    public Task AddAsync(LibraryTitle title, CancellationToken ct = default)
    {
        if (!SavedLibraryState.ValidTitle(title)) throw new LibrarySyncException("Invalid library title.");
        ValidateEditableId(title.ContentId);
        var added = title.AddedAt > 0 ? title : title with { AddedAt = clock.GetUtcNow().ToUnixTimeMilliseconds() };
        return store.EditAsync(slot, state =>
        {
            if (state.Items.TryGetValue(title.ContentId, out var saved) &&
                !saved.ContentType.Trim().Equals(title.ContentType.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new LibrarySyncException("A different title already uses this library ID.");
            return state.Edit(added.ContentId, added, remote != null);
        }, ct);
    }

    public Task RemoveAsync(string contentId, CancellationToken ct = default)
    {
        ValidateEditableId(contentId);
        return store.EditAsync(slot, state => state.Edit(contentId, null, remote != null), ct);
    }

    // DELETE trims its argument and URL path normalization interprets dot segments.
    private static void ValidateEditableId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id != id.Trim() || id.All(c => c == '.') || id.Any(char.IsControl))
            throw new LibrarySyncException("This library ID cannot be changed safely.");
    }

    /// <returns>True if a snapshot or nonempty delta page was committed.</returns>
    public Task<bool> SyncAsync(CancellationToken ct = default) => SyncAsync(reconcile: false, ct);

    /// <summary>Repair a stale cursor from current server rows without dropping pending edits.</summary>
    public Task<bool> ReconcileAsync(CancellationToken ct = default) => SyncAsync(reconcile: true, ct);

    private async Task<bool> SyncAsync(bool reconcile, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (remote == null) return false;
        await syncing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var lease = await store.AcquireSyncAsync(slot, ct).ConfigureAwait(false);
            var state = await store.ReadAsync(slot, ct).ConfigureAwait(false);
            var cursor = reconcile ? null : state.Cursor;
            var changed = cursor is null;
            if (cursor is null)
            {
                // The native server reads snapshot rows before reading its cursor. Replay edits during that gap.
                cursor = await remote.GetCursorAsync(slot, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (cursor < 0) throw InvalidResponse();
                var snapshot = await remote.SnapshotAsync(slot, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (snapshot?.Items == null || snapshot.Cursor < cursor ||
                    snapshot.Items.Any(item => !SavedLibraryState.ValidTitle(item))) throw InvalidResponse();
                await store.EditAsync(slot, current => current.Replace(snapshot.Items, cursor.Value), ct)
                    .ConfigureAwait(false);
            }
            changed |= await PullAsync(remote, cursor.Value, ct).ConfigureAwait(false);
            state = await store.ReadAsync(slot, ct).ConfigureAwait(false);
            if (state.Pending.Count == 0) return changed;

            // A bounded copy prevents edits made during upload from being acknowledged with an older request.
            foreach (var batch in state.Pending.Where(change => state.Items.ContainsKey(change.Key)).Chunk(BatchSize))
                await PushBatchAsync(remote, state, batch, ct).ConfigureAwait(false);
            foreach (var change in state.Pending.Where(change => !state.Items.ContainsKey(change.Key)))
            {
                ct.ThrowIfCancellationRequested();
                await remote.DeleteAsync(slot, change.Key, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                await store.EditAsync(slot, current => current.Acknowledge([change]), ct).ConfigureAwait(false);
            }
            // Pull server-side metadata merges without skipping changes from other clients.
            changed |= await PullAsync(remote, state.Cursor!.Value, ct).ConfigureAwait(false);
            return changed;
        }
        finally { syncing.Release(); }
    }

    private async Task PushBatchAsync(ILibraryRemote target, SavedLibraryState state,
        KeyValuePair<string, long>[] batch, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var items = batch.Select(change => state.Items[change.Key]).ToArray();
        try { await target.PushAsync(slot, items, ct).ConfigureAwait(false); }
        catch (LibraryBatchTooLargeException) when (batch.Length > 1)
        {
            // Long descriptions can hit the server byte limit before the item limit.
            var middle = batch.Length / 2;
            await PushBatchAsync(target, state, batch[..middle], ct).ConfigureAwait(false);
            await PushBatchAsync(target, state, batch[middle..], ct).ConfigureAwait(false);
            return;
        }
        ct.ThrowIfCancellationRequested();
        await store.EditAsync(slot, current => current.Acknowledge(batch), ct).ConfigureAwait(false);
    }

    private async Task<bool> PullAsync(ILibraryRemote source, long cursor, CancellationToken ct)
    {
        var initial = cursor;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var page = await source.DeltasAsync(slot, cursor, BatchSize, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (page?.Events == null || page.Events.Count > BatchSize ||
                page.Events.Any(e => e == null || string.IsNullOrWhiteSpace(e.Operation) ||
                    !SavedLibraryState.ValidTitle(e.Item))) throw InvalidResponse();
            var ordered = page.Events.OrderBy(e => e.EventId).ToArray();
            foreach (var change in ordered)
            {
                if (change.EventId <= cursor) throw InvalidResponse();
                cursor = change.EventId;
            }
            if (page.NextCursor != cursor || page.HasMore && ordered.Length == 0) throw InvalidResponse();
            if (ordered.Length != 0)
                await store.EditAsync(slot, current => current.Apply(ordered, page.NextCursor), ct).ConfigureAwait(false);
            if (!page.HasMore) return cursor != initial;
        }
    }

    private static LibrarySyncException InvalidResponse() => new("The library returned invalid sync data.");
}
