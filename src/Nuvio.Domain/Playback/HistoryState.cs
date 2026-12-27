namespace Nuvio.Domain.Playback;

/// <summary>Pending revisions are per resource. A newer checkpoint cannot be acknowledged by a late upload.</summary>
public sealed record HistoryRow(PlaybackProgress Value,
    string? ProgressType = null, string? WatchedType = null,
    long ProgressRevision = 0, long WatchedRevision = 0, long EditedAt = 0)
{
    public bool RemovesProgress() => Value.HistoryOnly || Value.ManualCompletion ||
        !Value.IsCompleted && Value.LastPositionMs <= 0;

    public ProgressEntry AsProgress()
    {
        var s = Value.Session;
        return new(Value.ProgressKey, s.ParentMetaId, ProgressType ?? HistoryIdentity.Of(s).DefaultType(),
            s.VideoId, s.SeasonNumber, s.EpisodeNumber, Value.LastPositionMs, Value.DurationMs,
            Value.LastUpdatedEpochMs);
    }

    public WatchedItem AsWatched()
    {
        var s = Value.Session;
        // A manual mark during a partial replay keeps the play count, but the remote membership
        // needs a fresh timestamp so another client can order it after the replay checkpoint.
        var stamp = Value.Watched?.LastWatchedEpochMs ?? EditedAt;
        if (Value.ManualCompletion) stamp = Math.Max(stamp, EditedAt);
        return new(s.ParentMetaId, WatchedType ?? HistoryIdentity.Of(s).DefaultType(), s.Title,
            s.SeasonNumber, s.EpisodeNumber, stamp);
    }

    public bool CanUpload()
    {
        var s = Value.Session;
        return s.IsCatalog && HistoryIdentity.SafeToken(s.ParentMetaId) && HistoryIdentity.SafeToken(s.VideoId)
            && HistoryIdentity.SafeToken(Value.ProgressKey) &&
            HistoryIdentity.ForCatalog(HistoryIdentity.Of(s).DefaultType(), s.ParentMetaId,
                s.SeasonNumber, s.EpisodeNumber) != null;
    }
}

public sealed record HistoryState(IReadOnlyList<HistoryRow> Rows, long Revision = 0, HistoryCursors? Cursors = null)
{
    // An unsupported server row still owns its key. Null means an older cache has never indexed those keys.
    public IReadOnlyList<string>? ReservedProgressKeys { get; init; }

    public void CheckProgressOwnership()
    {
        if (ReservedProgressKeys is not { Count: > 0 }) return;
        var reserved = ReservedProgressKeys.ToHashSet(StringComparer.Ordinal);
        if (Rows.Any(row => row.ProgressRevision != 0 && reserved.Contains(row.Value.ProgressKey)))
            throw new HistoryConflictException("Another server record owns a pending playback key.");
    }

    // Existing local preview history is a read-only starting point. Only new edits should enqueue writes.
    public static HistoryState FromLocal(IEnumerable<PlaybackProgress> entries) =>
        new(entries.Select(value => new HistoryRow(value)).ToArray());

    public HistoryState Edit(PlaybackProgress update, long now)
    {
        var rows = Rows.ToList();
        var index = rows.FindIndex(r => r.Value.Session.IsCatalog == update.Session.IsCatalog &&
            r.Value.ProgressKey == update.ProgressKey);
        var prior = index < 0 ? null : rows[index];
        if (prior?.Value == update) return this;
        if (prior != null && !prior.Value.Session.IsSameItem(update.Session))
            throw new HistoryConflictException("Another title already owns this playback key.");

        var revision = checked(Revision + 1);
        var row = (prior ?? new HistoryRow(update)) with { Value = update, EditedAt = now };
        if (row.CanUpload())
        {
            var watchedChanged = prior?.Value.Watched != update.Watched ||
                update.ManualCompletion && prior?.Value.ManualCompletion != true;
            var progressChanged = prior == null ? !row.RemovesProgress() :
                prior.RemovesProgress() != row.RemovesProgress() ||
                // Unmarking during a replay must preserve that checkpoint against an older completion.
                !row.RemovesProgress() && (prior.AsProgress() != row.AsProgress() ||
                    watchedChanged && update.Watched == null);
            if (progressChanged) row = row with { ProgressRevision = revision };
            if (watchedChanged) row = row with { WatchedRevision = revision };
        }
        else
        {
            if (!HistoryIdentity.WellFormed(update.ProgressKey) || !HistoryIdentity.WellFormed(update.Session.ParentMetaId) ||
                !HistoryIdentity.WellFormed(update.Session.VideoId))
                throw new HistoryConflictException("This playback key cannot be saved without changing its identity.");
            row = row with { ProgressRevision = 0, WatchedRevision = 0 };
        }
        if (index < 0) rows.Add(row);
        else rows[index] = row;
        return this with { Rows = rows, Revision = revision };
    }

    public HistoryState Acknowledge(IReadOnlyList<HistoryRow> sent, bool watched)
    {
        var revisions = sent.Select(row => watched ? row.WatchedRevision : row.ProgressRevision).ToHashSet();
        revisions.Remove(0);
        var rows = Rows.ToArray();
        var changed = false;
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (!revisions.Contains(watched ? row.WatchedRevision : row.ProgressRevision)) continue;
            rows[i] = watched
                ? row with { WatchedRevision = 0, WatchedType = row.Value.Watched == null ? null : row.AsWatched().ContentType }
                : row with { ProgressRevision = 0, ProgressType = row.RemovesProgress() ? null : row.AsProgress().ContentType };
            changed = true;
        }
        return changed ? this with { Rows = rows } : this;
    }
}
