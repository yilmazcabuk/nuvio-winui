namespace Nuvio.Domain.Playback;

/// <summary>Indexes one transaction by both the opaque progress key and the watched episode identity.</summary>
public sealed class HistoryMerge
{
    private readonly List<HistoryRow> rows;
    private readonly Dictionary<string, int> keys = new(StringComparer.Ordinal);
    private readonly HashSet<string> reserved;
    private readonly Dictionary<HistoryIdentity, int> identities = [];
    private readonly HistoryState before;
    private readonly int slot;

    public HistoryMerge(HistoryState state, int slot)
    {
        this.slot = slot;
        before = state;
        reserved = new(state.ReservedProgressKeys ?? [], StringComparer.Ordinal);
        rows = state.Rows.ToList();
        for (var i = 0; i < rows.Count; i++)
        {
            var value = rows[i].Value;
            if (!value.Session.IsCatalog) continue;
            var identity = HistoryIdentity.Of(value.Session);
            if (!keys.TryAdd(value.ProgressKey, i) || !identities.TryAdd(identity, i)) throw Ambiguous();
        }
    }

    public HistoryState Finish(HistoryCursors cursors) =>
        before with { Rows = rows.ToArray(), Cursors = cursors, ReservedProgressKeys = reserved.ToArray() };

    public void ReplaceProgress(IReadOnlyList<ProgressEntry> snapshot)
    {
        reserved.Clear();
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in snapshot)
            if (!present.Add(item.ProgressKey)) throw Ambiguous();
        // A provider can replace a deleted key before this device sees the tombstone.
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].ProgressType != null && !present.Contains(rows[i].Value.ProgressKey)) RemoveProgress(i);
        foreach (var item in snapshot) ApplyProgress(item, false);
    }

    public void ReplaceWatched(IReadOnlyList<WatchedItem> snapshot)
    {
        var present = new HashSet<HistoryIdentity>();
        foreach (var item in snapshot)
        {
            if (Identity(item) is not { } identity) continue;
            if (!present.Add(identity)) throw Ambiguous();
            // A complete snapshot can prove that the previous raw alias (e.g. "tv") was retired.
            // The native server uses the exact replacement type for future watched deletes.
            if (identities.TryGetValue(identity, out var index) && rows[index].WatchedType is { } previous &&
                previous != item.ContentType)
                rows[index] = ReleaseWatchedType(rows[index]);
            ApplyWatched(item, false);
        }
        foreach (var (identity, index) in identities)
            if (rows[index].WatchedType != null && !present.Contains(identity)) RemoveWatch(index);
    }

    public void ApplyProgress(ProgressEntry item, bool removed)
    {
        var key = item.ProgressKey;
        var found = keys.TryGetValue(key, out var index);
        var id = HistoryIdentity.ForCatalog(item.ContentType, item.ContentId, item.Season, item.Episode);
        if (removed)
        {
            reserved.Remove(key);
            // A generated local key is not proof that this profile held the deleted server record.
            if (!found || rows[index].ProgressType == null) return;
            var keyOnly = item.ContentId.Length == 0 && item.ContentType.Length == 0 &&
                item.Season == null && item.Episode == null;
            if (!keyOnly && id != HistoryIdentity.Of(rows[index].Value.Session)) throw Ambiguous();
            RemoveProgress(index);
            return;
        }

        if (id == null)
        {
            // Never upload over an unsupported type or a whole-series marker. Only retain keys
            // the client could actually send, without copying foreign URLs or local paths.
            if (found && rows[index].ProgressType != null) throw Ambiguous();
            if (HistoryIdentity.SafeToken(key)) reserved.Add(key);
            return;
        }
        if (found && id != HistoryIdentity.Of(rows[index].Value.Session)) throw Ambiguous();
        if (!HistoryIdentity.SafeToken(key)) throw Ambiguous();
        reserved.Remove(key);

        if (!found && identities.TryGetValue(id.Value, out index))
        {
            // Only a clean retired key or the initial local default may adopt the server's current key.
            var local = rows[index];
            var retired = local.RemovesProgress() && local.ProgressRevision == 0 && local.WatchedRevision == 0;
            // A queued DELETE targets one exact server key, even if it looks like a generated key.
            if (local.ProgressType != null || local.ProgressRevision != 0 && local.RemovesProgress() ||
                !retired && local.Value.ProgressKey != local.Value.Session.DefaultProgressKey())
                throw Ambiguous();
            keys.Remove(local.Value.ProgressKey);
            keys.Add(key, index);
            rows[index] = local with { Value = local.Value with { ProgressKey = key } };
            found = true;
        }

        var prior = found ? rows[index] : null;
        if (prior?.ProgressRevision > 0 && prior.EditedAt >= item.LastWatched)
        {
            // The previous PUT may have succeeded even when its acknowledgement was lost.
            var confirmed = !prior.RemovesProgress() && prior.AsProgress() == item;
            rows[index] = prior with
            {
                ProgressType = item.ContentType, ProgressRevision = confirmed ? 0 : prior.ProgressRevision
            };
            return;
        }
        var old = prior?.Value;
        if (old != null && !old.ManualCompletion && old.LastUpdatedEpochMs > item.LastWatched &&
            prior!.ProgressType != null) return;
        var session = new PlaybackSession(slot, item.ContentId,
            string.IsNullOrWhiteSpace(item.VideoId) ? key : item.VideoId,
            old?.Session.Title ?? item.ContentId, item.Season, item.Episode) { IsCatalog = true };
        var value = new PlaybackProgress(session, key, item.Position, item.Duration, item.LastWatched, false,
            Watched: old?.Watched).Normalize();
        // The two event feeds may arrive in either order. A delayed checkpoint preceding the last
        // watched mark is reversible on unmark, but must not make the title resumable immediately.
        if (!value.IsCompleted && prior?.WatchedType != null && old?.Watched?.LastWatchedEpochMs >= item.LastWatched)
            value = value with { IsCompleted = true, ManualCompletion = true };
        if (!value.IsCompleted && old?.ClearedWatch != null) value = value with { ClearedWatch = old.ClearedWatch };
        var next = (prior ?? new HistoryRow(value)) with
        {
            Value = value, ProgressRevision = 0, ProgressType = item.ContentType,
            // A newer server completion supersedes a queued unmark. Never turn that unmark into a PUT.
            WatchedRevision = value.IsCompleted && old?.Watched == null ? 0 : prior?.WatchedRevision ?? 0
        };
        if (found) rows[index] = next;
        else Add(id.Value, next);
    }

    private void RemoveProgress(int index)
    {
        var row = rows[index];
        var value = row.Value;
        // A completion inferred from progress alone has no independent watched record to keep alive.
        if (row.ProgressType != null && row.ProgressRevision == 0 && row.WatchedType == null &&
            row.WatchedRevision == 0 && value.IsCompleted && !value.ManualCompletion)
            value = value.MarkWatched(false, 0);
        // A deletion removes the resume point on other devices, but their prior checkpoint remains reversible.
        if (row.ProgressRevision == 0 && !value.IsCompleted)
            value = value with { HistoryOnly = true };
        rows[index] = row with { ProgressType = null, Value = value };
    }

    private static HistoryIdentity? Identity(WatchedItem item) =>
        HistoryIdentity.ForCatalog(item.ContentType, item.ContentId, item.Season, item.Episode);

    public void ApplyWatched(WatchedItem item, bool removed)
    {
        if (Identity(item) is not { } id) return;
        var found = identities.TryGetValue(id, out var index);
        if (removed)
        {
            if (found && rows[index].WatchedType == item.ContentType) RemoveWatch(index);
            return;
        }
        var stamp = HistoryIdentity.WatchedMilliseconds(item.WatchedAt);
        var title = string.IsNullOrWhiteSpace(item.Title) ? item.ContentId : item.Title;
        if (!found)
        {
            var session = new PlaybackSession(slot, item.ContentId, item.ContentId, title,
                item.Season, item.Episode) { IsCatalog = true };
            var value = new PlaybackProgress(session, session.DefaultProgressKey(), 0, 0, stamp, true,
                Watched: new(1, stamp)) { ManualCompletion = true };
            Add(id, new HistoryRow(value, WatchedType: item.ContentType));
            return;
        }

        var row = rows[index];
        if (row.WatchedType != null && row.WatchedType != item.ContentType) throw Ambiguous();
        if (row.WatchedRevision > 0 && row.EditedAt >= stamp &&
            (row.Value.Watched == null || row.AsWatched() != item))
        {
            rows[index] = row with { WatchedType = item.ContentType };
            return;
        }
        var current = row.Value;
        var count = (current.Watched ?? current.ClearedWatch)?.PlayCount ?? 1;
        var supersedesSeek = !current.IsCompleted && stamp >= current.LastUpdatedEpochMs &&
            (row.ProgressRevision == 0 || stamp > row.EditedAt);
        var completed = current.IsCompleted || supersedesSeek;
        // The server tracks whether a title was watched. Echoes never increment local plays.
        rows[index] = row with
        {
            WatchedType = item.ContentType, WatchedRevision = 0,
            ProgressRevision = supersedesSeek ? 0 : row.ProgressRevision,
            Value = current with
            {
                Session = current.Session with { Title = title },
                Watched = new WatchedHistory(count, stamp), ClearedWatch = null,
                // A progress deletion arrives before the corresponding manual mark. Undo must restore the checkpoint.
                HistoryOnly = current.HistoryOnly && (!completed || current.IsCompleted),
                IsCompleted = completed, ManualCompletion = current.ManualCompletion || completed && !current.IsCompleted
            }
        };
    }

    private void RemoveWatch(int index)
    {
        var row = rows[index];
        var value = row.WatchedRevision == 0 ? row.Value.MarkWatched(false, 0) : row.Value;
        rows[index] = ReleaseWatchedType(row) with { Value = value };
    }

    // A confirmed removal satisfies the pending DELETE for that exact raw type. A new play remains pending.
    private static HistoryRow ReleaseWatchedType(HistoryRow row) => row with
    {
        WatchedType = null, WatchedRevision = row.Value.Watched == null ? 0 : row.WatchedRevision
    };

    private void Add(HistoryIdentity id, HistoryRow row)
    {
        if (!keys.TryAdd(row.Value.ProgressKey, rows.Count) || !identities.TryAdd(id, rows.Count)) throw Ambiguous();
        rows.Add(row);
    }

    private static HistoryConflictException Ambiguous() => new("Playback history contains conflicting identities.");
}
