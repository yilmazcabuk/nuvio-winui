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
    public void KeyOnlyDeletionNeedsAnExistingServerBinding()
    {
        var local = PlaybackProgress.Capture(Episode, 12000, 180000, false, 10)!;
        var merge = new HistoryMerge(HistoryState.FromLocal([local]), 2);
        var deleted = new ProgressEntry(local.ProgressKey, "", "", "", null, null, 0, 0, 0);
        merge.ApplyProgress(deleted, true);
        Assert.Equal(local, Assert.Single(merge.Finish(Cursor).Rows).Value);

        merge.ApplyProgress(Remote with { ProgressKey = local.ProgressKey }, false);
        merge.ApplyProgress(deleted, true);
        Assert.True(Assert.Single(merge.Finish(Cursor).Rows).Value.HistoryOnly);
    }

    [Fact]
    public void ContradictoryDeleteMetadataCannotHideTheOwnerOfTheKey()
    {
        var merge = new HistoryMerge(Load(), 2);
        Assert.Throws<HistoryConflictException>(() => merge.ApplyProgress(Remote with { Episode = 4 }, true));
        Assert.Equal(Remote.Position, Assert.Single(merge.Finish(Cursor).Rows).Value.ResumePosition(0));
        // A different video ID or a known alias alone does not change the episode.
        merge.ApplyProgress(Remote with { ContentType = "tv", VideoId = "other-provider" }, true);
        Assert.True(Assert.Single(merge.Finish(Cursor).Rows).Value.HistoryOnly);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PendingDeleteNeverMovesFromTheGeneratedKeyToANativeFallback(bool snapshot)
    {
        var generated = Remote with { ProgressKey = Episode.DefaultProgressKey() };
        var replacement = Remote with { ProgressKey = "show:1:3" };
        var previous = new HistoryMerge(HistoryState.FromLocal([]), 2);
        previous.ApplyProgress(generated, false);
        var saved = previous.Finish(Cursor);
        var pending = saved.Edit(saved.Rows[0].Value.SetHidden(true), 700);
        var merge = new HistoryMerge(pending, 2);
        if (snapshot)
            Assert.Throws<HistoryConflictException>(() => merge.ReplaceProgress([replacement]));
        else
        {
            merge.ApplyProgress(generated, true);
            var restart = new HistoryMerge(merge.Finish(Cursor), 2);
            Assert.Throws<HistoryConflictException>(() => restart.ApplyProgress(replacement, false));
        }
        var row = Assert.Single(pending.Rows);
        Assert.Equal(generated.ProgressKey, row.Value.ProgressKey);
        Assert.True(row.ProgressRevision > 0);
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
    public void AWatchedMarkAndOlderCheckpointConvergeInEitherOrder()
    {
        var first = new HistoryMerge(HistoryState.FromLocal([]), 2);
        first.ApplyWatched(Watch, false);
        var restart = new HistoryMerge(first.Finish(Cursor), 2);
        restart.ApplyProgress(Remote, false);
        var result = Assert.Single(restart.Finish(Cursor).Rows);
        Assert.True(result.Value.IsCompleted);
        Assert.Equal(0, result.Value.ResumePosition(0));
        Assert.Equal(Remote.Position, result.Value.MarkWatched(false, 500).ResumePosition(0));
        var second = new HistoryMerge(Load(), 2);
        second.ApplyWatched(Watch, false);
        Assert.Equal(result, Assert.Single(second.Finish(Cursor).Rows));
        restart.ApplyProgress(Remote with { LastWatched = 400 }, false);
        Assert.Equal(Remote.Position, Assert.Single(restart.Finish(Cursor).Rows).Value.ResumePosition(0));
    }

    [Fact]
    public void LaterManualWatchSupersedesOnlyAnOlderOfflineSeek()
    {
        var original = Load();
        var pending = original.Edit(original.Rows[0].Value with { LastUpdatedEpochMs = 150, LastPositionMs = 40000 }, 150);
        var merge = new HistoryMerge(pending, 2);
        merge.ApplyProgress(Remote, true);
        merge.ApplyWatched(Watch, false);
        var result = Assert.Single(merge.Finish(Cursor).Rows);
        Assert.Equal(0, result.ProgressRevision);
        Assert.True(result.Value.IsCompleted);
        Assert.Equal(40000, result.Value.MarkWatched(false, 400).ResumePosition(0));
        var newer = new HistoryMerge(pending, 2);
        newer.ApplyWatched(Watch with { WatchedAt = 101 }, false);
        var retained = Assert.Single(newer.Finish(Cursor).Rows);
        Assert.True(retained.ProgressRevision > 0);
        Assert.Equal(40000, retained.Value.ResumePosition(0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemovingCompletedProgressRetainsOnlyIndependentWatches(bool independent)
    {
        var merge = new HistoryMerge(Load(), 2);
        merge.ApplyProgress(Remote with { Position = Remote.Duration }, false);
        if (independent) merge.ApplyWatched(Watch, false);
        merge.ApplyProgress(Remote, true);
        var value = Assert.Single(merge.Finish(Cursor).Rows).Value;
        Assert.Equal(independent, value.Watched != null);
        Assert.Equal(independent, value.IsCompleted);
        Assert.Equal(0, value.ResumePosition(0));
    }

    [Fact]
    public void SnapshotCanReplaceRetiredWatchedAliasWhileRetainingTheExactWireType()
    {
        var merge = new HistoryMerge(Load(), 2);
        merge.ApplyWatched(Watch, false);
        var replacement = Watch with { ContentType = "Series" };
        merge.ReplaceWatched([replacement]);
        merge.ApplyWatched(Watch, true);
        var state = merge.Finish(Cursor);
        Assert.NotNull(state.Rows[0].Value.Watched);
        var pending = state.Edit(state.Rows[0].Value.MarkWatched(false, 300), 300);
        Assert.Equal("Series", Assert.Single(pending.Rows).AsWatched().ContentType);
        Assert.Throws<HistoryConflictException>(() => new HistoryMerge(state, 2).ReplaceWatched([Watch, replacement]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfirmedRemovalCannotRetargetAPendingUnmarkToAReplacementAlias(bool snapshot)
    {
        var original = new HistoryMerge(HistoryState.FromLocal([]), 2);
        original.ApplyWatched(Watch, false);
        var state = original.Finish(Cursor);
        var local = state.Edit(state.Rows[0].Value.MarkWatched(false, 300), 300);
        Assert.True(local.Rows[0].WatchedRevision > 0);
        var merge = new HistoryMerge(local, 2);
        var replacement = Watch with { ContentType = "Series" };
        if (snapshot) merge.ReplaceWatched([replacement]);
        else
        {
            merge.ApplyWatched(Watch, true);
            var cleared = merge.Finish(Cursor);
            Assert.Equal(0, Assert.Single(cleared.Rows).WatchedRevision);
            merge = new HistoryMerge(cleared, 2);
            merge.ApplyWatched(replacement, false);
        }
        var result = Assert.Single(merge.Finish(Cursor).Rows);
        Assert.Equal(0, result.WatchedRevision);
        Assert.Equal("Series", result.WatchedType);
        Assert.Equal(1, result.Value.Watched?.PlayCount);
    }

    [Fact]
    public void RetiringAWatchedAliasDoesNotAcknowledgeANewerPlayback()
    {
        var original = new HistoryMerge(HistoryState.FromLocal([]), 2);
        original.ApplyWatched(Watch, false);
        var state = original.Finish(Cursor);
        var completion = PlaybackProgress.Capture(Episode, 175000, 180000, false, 400)!
            .WithHistory([state.Rows[0].Value], startsPlayback: true);
        var merge = new HistoryMerge(state.Edit(completion, 400), 2);
        merge.ApplyWatched(Watch, true);
        var result = Assert.Single(merge.Finish(Cursor).Rows);
        Assert.True(result.WatchedRevision > 0);
        Assert.Equal(2, result.Value.Watched?.PlayCount);
    }

    [Fact]
    public void ManualRewatchDuringReplayPublishesTheEditTimeWithoutCountingAnExtraPlay()
    {
        var original = new HistoryMerge(Load(), 2);
        original.ApplyWatched(Watch with { WatchedAt = 50 }, false);
        var replay = original.Finish(Cursor);
        var local = replay.Edit(replay.Rows[0].Value.MarkWatched(true, 300), 300);
        var pending = Assert.Single(local.Rows);
        Assert.True(pending.WatchedRevision > 0);
        Assert.True(pending.RemovesProgress());
        Assert.Equal(300, pending.AsWatched().WatchedAt);
        var other = new HistoryMerge(replay, 2);
        other.ApplyProgress(Remote, true);
        other.ApplyWatched(pending.AsWatched(), false);
        var result = Assert.Single(other.Finish(Cursor).Rows).Value;
        Assert.True(result.IsCompleted);
        Assert.Equal(1, result.Watched?.PlayCount);
        Assert.Equal(Remote.Position, result.MarkWatched(false, 400).ResumePosition(0));

        var lostReply = new HistoryMerge(local, 2);
        lostReply.ApplyWatched(pending.AsWatched(), false);
        var confirmed = Assert.Single(lostReply.Finish(Cursor).Rows);
        Assert.Equal(0, confirmed.WatchedRevision);
        Assert.Equal(new WatchedHistory(1, 300), confirmed.Value.Watched);
    }

    [Fact]
    public void GeneratedKeyAdoptsTheNativeFallbackOnlyForTheSameEpisode()
    {
        var fresh = PlaybackProgress.Capture(Episode, 45000, 180000, false, 300)!;
        var state = HistoryState.FromLocal([]).Edit(fresh, 300);
        var native = Remote with { ProgressKey = "show:1:3" };
        var merge = new HistoryMerge(state, 2);
        merge.ApplyProgress(native, false);
        var adopted = Assert.Single(merge.Finish(Cursor).Rows);
        Assert.Equal("show:1:3", adopted.AsProgress().ProgressKey);
        Assert.Equal(45000, adopted.AsProgress().Position);
        var conflicting = native with { ContentId = "show:1:3", Season = null, Episode = null, ContentType = "movie" };
        Assert.Throws<HistoryConflictException>(() => merge.ApplyProgress(conflicting, false));
        Assert.Throws<HistoryConflictException>(() => new HistoryMerge(state, 2).ApplyProgress(
            Remote with { ProgressKey = fresh.ProgressKey, Episode = 4 }, false));
        Assert.Equal("show_s1e3", Assert.Single(state.Rows).Value.ProgressKey);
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
