using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Playback;

public sealed class HistoryMergeTests
{
    private static readonly ProgressEntry Remote =
        new("Opaque #42/?%ß", "show", "Series", "provider-v1", 1, 3, 30000, 180000, 100);
    private static readonly WatchedItem Watch = new("show", "tv", "A show", 1, 3, 200);
    private static readonly PlaybackSession Episode = new(2, "show", "provider-v2", "A show", 1, 3) { IsCatalog = true };
    private static readonly HistoryCursors Cursor = new(23, 7);
    private static HistoryState Load()
    {
        var merge = new HistoryMerge(HistoryState.FromLocal([]), 2);
        merge.ReplaceProgress([Remote]);
        merge.ReplaceWatched([]);
        return merge.Finish(Cursor);
    }

    [Fact]
    public void PendingCheckpointReusesTheServerKeyWithoutLosingNewerPlayback()
    {
        var sample = PlaybackProgress.Capture(Episode, 50000, 180000, false, 150)!;
        var merge = new HistoryMerge(HistoryState.FromLocal([]).Edit(sample, 150), 2);
        merge.ReplaceProgress([Remote]);
        var result = Assert.Single(merge.Finish(Cursor).Rows);
        Assert.Equal(Remote.ProgressKey, result.Value.ProgressKey);
        Assert.Equal("Series", result.AsProgress().ContentType);
        Assert.Equal(50000, result.AsProgress().Position);
        Assert.Equal(1, result.ProgressRevision);
        Assert.Equal("provider-v2", result.AsProgress().VideoId);
    }

    [Fact]
    public void NewerServerProgressSupersedesAnOfflineCheckpoint()
    {
        var state = Load();
        var sample = state.Rows[0].Value with { LastUpdatedEpochMs = 110 };
        var merge = new HistoryMerge(state.Edit(sample, 110), 2);
        merge.ApplyProgress(Remote with { LastWatched = 200, Position = 9000 }, false);
        var row = Assert.Single(merge.Finish(Cursor).Rows);
        Assert.Equal(0, row.ProgressRevision);
        Assert.Equal(9000, row.Value.LastPositionMs);
    }

    [Fact]
    public void RemoteHideRestoresTheInitialOpaqueKey()
    {
        var merge = new HistoryMerge(Load(), 2);
        merge.ApplyProgress(Remote, true);
        var state = merge.Finish(Cursor);
        var hidden = state.Rows[0].Value;
        Assert.Equal(0, hidden.ResumePosition(0));
        var restored = state.Edit(hidden.SetHidden(false), 120).Rows[0];
        Assert.Equal(Remote.ProgressKey, restored.AsProgress().ProgressKey);
        Assert.Equal(30000, restored.Value.ResumePosition(0));
        Assert.True(restored.ProgressRevision > 0);
    }

    [Fact]
    public void ReplayKeepsOneWatchThroughRepeatedSnapshotsAndExplicitRemoval()
    {
        var merge = new HistoryMerge(Load(), 2);
        merge.ApplyWatched(Watch, false);
        merge.ApplyWatched(Watch, false);
        var completed = Assert.Single(merge.Finish(Cursor).Rows);
        Assert.True(completed.Value.IsCompleted);
        Assert.Equal(1, completed.Value.Watched?.PlayCount);
        Assert.Equal("tv", completed.AsWatched().ContentType);
        merge.ReplaceProgress([Remote with { LastWatched = 300, Position = 5000 }]);
        merge.ReplaceWatched([Watch]);
        var replay = Assert.Single(merge.Finish(Cursor).Rows);
        Assert.Equal(5000, replay.Value.ResumePosition(0));
        Assert.Equal(1, replay.Value.Watched?.PlayCount);
        merge.ReplaceWatched([]);
        var cleared = Assert.Single(merge.Finish(Cursor).Rows);
        Assert.Null(cleared.Value.Watched);
        Assert.Equal(5000, cleared.Value.ResumePosition(0));
    }

    [Fact]
    public void AQueuedUnmarkCannotBecomeAWatchUploadDuringPull()
    {
        var initial = new HistoryMerge(Load(), 2);
        initial.ApplyWatched(Watch with { WatchedAt = 50 }, false);
        var replay = initial.Finish(Cursor);
        var pending = replay.Edit(replay.Rows[0].Value.MarkWatched(false, 300), 300);
        var remote = new HistoryMerge(pending, 2);
        remote.ApplyProgress(Remote with { Position = 180000, LastWatched = 200 }, false);
        remote.ApplyWatched(Watch, false);
        var row = Assert.Single(remote.Finish(Cursor).Rows);
        Assert.Null(row.Value.Watched);
        Assert.Equal(Remote.Position, row.Value.ResumePosition(0));
        Assert.True(row.WatchedRevision > 0);
        Assert.True(row.ProgressRevision > 0);
        remote.ApplyProgress(Remote with { Position = 180000, LastWatched = 400 }, false);
        Assert.Equal(0, Assert.Single(remote.Finish(Cursor).Rows).WatchedRevision);
    }

    [Fact]
    public void WatchedOnlyRecordAdoptsTheRealKeyOnPartialReplay()
    {
        var merge = new HistoryMerge(HistoryState.FromLocal([]), 2);
        merge.ApplyWatched(Watch, false);
        merge.ApplyWatched(Watch with { Season = null, Episode = null }, false);
        merge.ApplyProgress(Remote with { LastWatched = 400 }, false);
        var item = Assert.Single(merge.Finish(Cursor).Rows);
        Assert.Equal(Remote.ProgressKey, item.Value.ProgressKey);
        Assert.Equal(Remote.Position, item.Value.ResumePosition(0));
        Assert.NotNull(item.Value.Watched);
    }

    [Fact]
    public void AReplacementKeyAfterDeletionWorksForDeltasOrFullReconciliation()
    {
        var replacement = Remote with { ProgressKey = Episode.DefaultProgressKey(), Position = 42000, LastWatched = 500 };
        var snapshot = new HistoryMerge(Load(), 2);
        snapshot.ReplaceProgress([replacement]);
        var changes = new HistoryMerge(Load(), 2);
        changes.ApplyProgress(Remote, true);
        changes.ApplyProgress(replacement, false);
        Assert.Equal(replacement, Assert.Single(snapshot.Finish(Cursor).Rows).AsProgress());
        Assert.Equal(replacement, Assert.Single(changes.Finish(Cursor).Rows).AsProgress());
        var original = Load();
        var queued = original.Edit(original.Rows[0].Value.SetHidden(true), 700);
        Assert.Throws<HistoryConflictException>(() => new HistoryMerge(queued, 2).ReplaceProgress([replacement]));
    }

    [Fact]
    public void ConflictingIdentitiesNeverReplaceAStoredRecord()
    {
        var state = Load();
        var merge = new HistoryMerge(state, 2);
        Assert.Throws<HistoryConflictException>(() => merge.ApplyProgress(Remote with { Episode = 4 }, false));
        Assert.Throws<HistoryConflictException>(() => merge.ApplyProgress(Remote with { ProgressKey = "other" }, false));
        Assert.Equal(Remote, state.Rows[0].AsProgress());
    }
}
