using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Settings;

namespace Nuvio.Tests.Playback;

public sealed class HistorySyncTests : IDisposable
{
    private static readonly PlaybackSession Episode = new(2, "show", "video", "Episode", 3, 4) { IsCatalog = true };
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-history-sync-");
    private readonly Server server = new();
    private JsonHistoryStore Store(string client) => new(Path.Combine(root.FullName, client));
    private HistorySyncService Sync(string client) => new(Store(client), 2, server);
    private PlaybackProgressService Play(string client) =>
        new(new AccountPlaybackStore(Store(client), TimeProvider.System), TimeProvider.System);
    private async Task<PlaybackProgress> Saved(string client) => Assert.Single(await Play(client).ListAsync(2));

    [Fact]
    public async Task ProfileSyncAttemptsPreferencesFirstAndIsolatesFailures()
    {
        var preferences = new BrokenPreferences();
        var sync = new ProfileSyncService(
            new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName), preferences, 2),
            new SavedLibraryService(new ProtectedLibraryStore(root.FullName, b => b, b => b), 2, TimeProvider.System),
            Sync("A"));
        await Play("A").RecordAsync(Episode, 17000, 180000);
        server.DuringProgress = () => { Assert.Equal(1, preferences.Reads); return Task.CompletedTask; };
        var result = await sync.SyncAsync(ProfileResources.All, false, default);
        Assert.Equal(ProfileResources.Preferences, result.Failed);
        Assert.Equal(ProfileResources.Preferences | ProfileResources.History, result.Changed);
        Assert.Equal(17000, Assert.Single(server.Progress.Values).Position);
        var retry = await sync.SyncAsync(ProfileResources.History, false, default);
        Assert.Equal(ProfileResources.None, retry.Changed);
        Assert.Equal(1, preferences.Reads);
    }

    [Fact]
    public async Task ReopeningUsesTheCurrentRowsEvenWhenOlderTransactionsLeaveTheCursorUnchanged()
    {
        ProfileSyncCoordinator Open() => new(new ProfileSyncService(
            new ProfileSettingsService(new JsonProfileSettingsStore(root.FullName)),
            new SavedLibraryService(new ProtectedLibraryStore(root.FullName, b => b, b => b), 2, TimeProvider.System),
            Sync("A")), default, TimeProvider.System);
        var session = Open();
        await Play("A").RecordAsync(Episode, 17000, 180000);
        await session.RequestAsync(ProfileResources.History);
        var original = Assert.Single(server.Progress.Values);

        // Both changes committed after a higher event was observed. The delta endpoint has nothing newer.
        var added = Episode with { EpisodeNumber = 5 };
        server.Progress.Clear();
        server.Progress[added.DefaultProgressKey()] = original with
            { ProgressKey = added.DefaultProgressKey(), Episode = 5, Position = 21000 };
        Assert.Equal(ProfileResources.None, (await session.RequestAsync(ProfileResources.History))!.Changed);
        Assert.Equal(17000, await Play("A").ResumeAsync(Episode, 0));
        Assert.Equal(0, await Play("A").ResumeAsync(added, 0));

        var pending = Episode with { EpisodeNumber = 6 };
        await Play("A").RecordAsync(pending, 33000, 180000);
        var result = await Open().RequestAsync(ProfileResources.History);
        Assert.Equal(new ProfileSyncResult(ProfileResources.History, ProfileResources.None), result);
        Assert.Equal(0, await Play("A").ResumeAsync(Episode, 0));
        Assert.Equal(21000, await Play("A").ResumeAsync(added, 0));
        Assert.Equal(33000, server.Progress[pending.DefaultProgressKey()].Position);
        Assert.Equal(2, server.Progress.Count);
    }

    private sealed class BrokenPreferences : IProfileSettingsRemote
    {
        public int Reads { get; private set; }
        public Task<RemoteProfileSettings> ReadSettingsAsync(int slot, CancellationToken ct)
        {
            Reads++;
            throw new IOException();
        }

        public Task PushSettingsAsync(int slot, RemoteProfileSettings basis, ProfileSettingsUpdate update, CancellationToken ct)
            => throw new InvalidOperationException();
    }

    [Fact]
    public async Task UndoBeforeTheNextSyncKeepsBothClientsAtTheSameCheckpoint()
    {
        await Play("A").RecordAsync(Episode, 17000, 180000);
        await Sync("A").SyncAsync();
        await Sync("B").SyncAsync();
        await Play("B").SetHiddenAsync(Episode, true);
        Assert.Equal(0, await Play("B").ResumeAsync(Episode, 0));
        await Play("B").SetHiddenAsync(Episode, false);
        await Sync("B").SyncAsync();
        await Sync("A").SyncAsync();
        Assert.Equal(17000, Assert.Single(server.Progress.Values).Position);
        Assert.Equal(17000, await Play("A").ResumeAsync(Episode, 0));
        Assert.Equal(17000, await Play("B").ResumeAsync(Episode, 0));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    public async Task TwoClientsRecoverAHiddenEpisodeAndReverseManualCompletion(string undoOn)
    {
        await Play("A").RecordAsync(Episode, 17000, 180000);
        await Sync("A").SyncAsync();
        Assert.True(await Sync("B").SyncAsync());
        Assert.Equal(17000, await Play("B").ResumeAsync(Episode with { VideoId = "other" }, 180000));
        await Play("B").SetHiddenAsync(Episode, true);
        await Sync("B").SyncAsync();
        await Sync("A").SyncAsync();
        Assert.True((await Saved("A")).HistoryOnly);
        Assert.Empty(server.Progress);
        await Play("A").SetHiddenAsync(Episode, false);
        await Sync("A").SyncAsync();
        await Sync("B").SyncAsync();
        Assert.Equal(17000, (await Saved("B")).ResumePosition(0));
        await Play("B").MarkWatchedAsync(Episode, true);
        await Sync("B").SyncAsync();
        await Sync("A").SyncAsync();
        Assert.Equal(1, (await Saved("A")).Watched?.PlayCount);
        Assert.Empty(server.Progress);
        Assert.Single(server.Watches);
        await Play(undoOn).MarkWatchedAsync(Episode, false);
        await Sync(undoOn).SyncAsync();
        await Sync(undoOn == "A" ? "B" : "A").SyncAsync();
        Assert.Equal(17000, (await Saved("B")).ResumePosition(0));
        Assert.Equal(17000, (await Saved("A")).ResumePosition(0));
        Assert.Null((await Saved("A")).Watched);
        Assert.Empty(server.Watches);
        Assert.False(await Sync("A").SyncAsync());
        Assert.Equal(new HistoryCursors(5, 2), (await Store("A").ReadAsync(2, default)).Cursors);
    }

    [Fact]
    public async Task UnmarkDuringPositionUploadCancelsTheUnsentWatchedUpload()
    {
        await Play("A").RecordAsync(Episode, 175000, 180000);
        server.DuringProgress = async () => await Play("A").MarkWatchedAsync(Episode, false);
        await Sync("A").SyncAsync();
        Assert.Empty(server.WatchEvents);
        var pending = Assert.Single((await Store("A").ReadAsync(2, default)).Rows);
        Assert.Null(pending.Value.Watched);
        Assert.True(pending.WatchedRevision > 0);
        await Sync("A").SyncAsync();
        await Sync("B").SyncAsync();
        Assert.Empty(server.Progress);
        Assert.Empty(server.Watches);
        Assert.Empty(await Play("B").ListAsync(2));
    }

    [Fact]
    public async Task SeekDuringAnEmptyPullUploadsOnlyTheLatestPosition()
    {
        await Sync("A").SyncAsync();
        await Play("A").RecordAsync(Episode, 17000, 180000);
        server.DuringProgressRead = async () => await Play("A").RecordAsync(Episode, 40000, 180000);
        await Sync("A").SyncAsync();
        Assert.Single(server.Batches);
        Assert.Equal(40000, Assert.Single(server.Progress.Values).Position);
        Assert.Equal(0, Assert.Single((await Store("A").ReadAsync(2, default)).Rows).ProgressRevision);
    }

    [Fact]
    public async Task ConcurrentSyncCannotDuplicateAnUploadOrBlockNewLocalEdits()
    {
        var sync = Sync("A");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.DuringProgress = () =>
        {
            entered.SetResult();
            return resume.Task;
        };
        await Play("A").RecordAsync(Episode, 9000, 180000);
        var first = sync.SyncAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancel = new CancellationTokenSource();
            var second = sync.SyncAsync(ct: cancel.Token);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
            await Assert.ThrowsAnyAsync<IOException>(() => Sync("A").SyncAsync());
            await Play("A").RecordAsync(Episode, 27000, 180000);
        }
        finally
        {
            resume.SetResult();
            await first;
        }
        Assert.Single(server.Batches);
        await sync.SyncAsync();
        Assert.Equal(27000, Assert.Single(server.Progress.Values).Position);
        Assert.Equal(2, server.Batches.Count);
    }

    [Fact]
    public async Task DelayedReplyCannotAcknowledgeAConcurrentSeek()
    {
        await Play("A").RecordAsync(Episode, 30000, 180000);
        server.DuringProgress = async () => await Play("A").RecordAsync(Episode, 12000, 180000);
        await Sync("A").SyncAsync();
        Assert.True((await Store("A").ReadAsync(2, default)).Rows[0].ProgressRevision > 0);
        Assert.Equal(12000, (await Saved("A")).LastPositionMs);
        await Sync("A").SyncAsync();
        Assert.Equal(12000, Assert.Single(server.Progress.Values).Position);
        Assert.Equal(0, (await Store("A").ReadAsync(2, default)).Rows[0].ProgressRevision);
    }

    [Fact]
    public async Task ACommittedUploadWithALostReplyIsConfirmedByItsEchoAfterRestart()
    {
        await Play("A").RecordAsync(Episode, 175000, 180000);
        server.DuringProgress = () => throw new IOException("Lost position response");
        await Assert.ThrowsAsync<IOException>(() => Sync("A").SyncAsync());
        server.DuringProgress = null;
        server.LoseWatchReply = true;
        await Assert.ThrowsAsync<IOException>(() => Sync("A").SyncAsync());
        await Sync("A").SyncAsync();
        var row = Assert.Single((await Store("A").ReadAsync(2, default)).Rows);
        Assert.Equal((0, 0), (row.ProgressRevision, row.WatchedRevision));
        Assert.Equal(1, row.Value.Watched?.PlayCount);
        Assert.Single(server.Batches);
        Assert.Single(server.WatchEvents);
    }

    [Fact]
    public async Task AFailedWatchUploadLeavesOnlyOneResourcePendingAfterRestart()
    {
        await Play("A").RecordAsync(Episode, 175000, 180000);
        server.FailWatch = true;
        await Assert.ThrowsAsync<IOException>(() => Sync("A").SyncAsync());
        var queued = Assert.Single((await Store("A").ReadAsync(2, default)).Rows);
        Assert.Equal(0, queued.ProgressRevision);
        Assert.True(queued.WatchedRevision > 0);
        await Sync("A").SyncAsync();
        await Sync("A").SyncAsync(reconcile: true);
        await Sync("B").SyncAsync();
        Assert.Equal(1, (await Saved("B")).Watched?.PlayCount);
        Assert.Equal(1, (await Saved("A")).Watched?.PlayCount);
        Assert.Equal([1], server.Batches);
        Assert.Single(server.WatchEvents);
    }

    [Fact]
    public async Task RestartAfterBatchFailurePreserves501RowsWithSeparateCursors()
    {
        var rows = Enumerable.Range(1, 501).Select(i =>
        {
            var session = Episode with { EpisodeNumber = i };
            return new HistoryRow(PlaybackProgress.Capture(session, 1000, 180000, false, 1)!, ProgressRevision: i);
        }).ToArray();
        await Store("A").EditAsync(2, _ => new(rows, 501), default);
        await Sync("B").SyncAsync();
        server.FailBatch = 2;
        await Assert.ThrowsAsync<IOException>(() => Sync("A").SyncAsync());
        Assert.Single((await Store("A").ReadAsync(2, default)).Rows, r => r.ProgressRevision > 0);
        await Sync("A").SyncAsync();
        server.BrokenPageAt = 500;
        await Assert.ThrowsAsync<HistorySyncException>(() => Sync("B").SyncAsync());
        Assert.Equal(new HistoryCursors(500, 0), (await Store("B").ReadAsync(2, default)).Cursors);
        server.BrokenPageAt = null;
        await Sync("B").SyncAsync();
        Assert.Equal([500, 1, 1], server.Batches);
        Assert.Equal(501, (await Play("B").ListAsync(2)).Count);
    }

    [Fact]
    public async Task ALocalPathNeverLeavesTheProfileDuringNormalOrFullSync()
    {
        await Play("A").RecordAsync(new(2, @"C:\x.mkv", @"C:\x.mkv", "x"), 160000, 180000, true);
        await Sync("A").SyncAsync();
        await Sync("A").SyncAsync(reconcile: true);
        Assert.Empty(server.Progress);
        Assert.Empty(server.Watches);
        Assert.True((await Saved("A")).IsCompleted);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnUnmappedServerKeyCannotBeOverwrittenOrDeletedAfterRestart(bool fromDelta, bool hide)
    {
        if (fromDelta) await Sync("A").SyncAsync();
        var marker = new ProgressEntry(Episode.DefaultProgressKey(), "another-show", "series", "entire-series",
            null, null, 1000, 180000, 1);
        await server.PushProgressAsync(2, [marker], default);
        await Sync("A").SyncAsync();
        Assert.Empty(await Play("A").ListAsync(2));

        await Play("A").RecordAsync(Episode, 24000, 180000);
        if (hide) await Play("A").SetHiddenAsync(Episode, true);
        await Assert.ThrowsAsync<HistorySyncException>(() => Sync("A").SyncAsync());
        Assert.Equal(marker, Assert.Single(server.Progress.Values));
        var queued = Assert.Single((await Store("A").ReadAsync(2, default)).Rows);
        Assert.True(queued.ProgressRevision > 0);
        Assert.Equal(24000, queued.Value.LastPositionMs);
        Assert.Equal(hide, queued.Value.HistoryOnly);

        await server.DeleteProgressAsync(2, marker.ProgressKey, default);
        await Sync("A").SyncAsync(reconcile: fromDelta);
        if (hide) Assert.Empty(server.Progress);
        else Assert.Equal("show", Assert.Single(server.Progress.Values).ContentId);
        Assert.Equal(0, Assert.Single((await Store("A").ReadAsync(2, default)).Rows).ProgressRevision);
    }

    [Fact]
    public async Task AnOlderCursorCannotBypassMissingServerKeyReservations()
    {
        var occupied = new ProgressEntry(Episode.DefaultProgressKey(), "other", "unknown", "v",
            null, null, 1000, 180000, 1);
        await server.PushProgressAsync(2, [occupied], default);
        // Earlier documents advanced the cursor after ignoring unsupported content.
        await Store("A").EditAsync(2, _ => new HistoryState([], 0, new(1, 0)), default);
        await Play("A").RecordAsync(Episode, 5000, 180000);
        await Assert.ThrowsAsync<HistorySyncException>(() => Sync("A").SyncAsync());
        Assert.Equal(occupied, Assert.Single(server.Progress.Values));
        Assert.Equal(5000, (await Saved("A")).LastPositionMs);
    }

    public void Dispose() => root.Delete(true);

    private sealed class Server : IHistoryRemote
    {
        public readonly Dictionary<string, ProgressEntry> Progress = new();
        public readonly Dictionary<HistoryIdentity, WatchedItem> Watches = new();
        private readonly List<HistoryDelta<ProgressEntry>> progressEvents = [];
        public readonly List<HistoryDelta<WatchedItem>> WatchEvents = [];
        public List<int> Batches { get; } = [];
        public Func<Task>? DuringProgress { get; set; }
        public Func<Task>? DuringProgressRead { get; set; }
        public int FailBatch { get; set; }
        public bool FailWatch { get; set; }
        public bool LoseWatchReply { get; set; }
        public long? BrokenPageAt { get; set; }

        public Task<HistoryCursors> GetHistoryCursorsAsync(int slot, CancellationToken ct)
        {
            Assert.Equal(2, slot);
            return Task.FromResult(new HistoryCursors(progressEvents.Count, WatchEvents.Count));
        }

        public Task<HistorySnapshot<ProgressEntry>> ProgressSnapshotAsync(int slot, CancellationToken ct) =>
            Task.FromResult(new HistorySnapshot<ProgressEntry>(Progress.Values.ToArray(), progressEvents.Count));

        public Task<HistorySnapshot<WatchedItem>> WatchedSnapshotAsync(int slot, CancellationToken ct) =>
            Task.FromResult(new HistorySnapshot<WatchedItem>(Watches.Values.ToArray(), WatchEvents.Count));

        public async Task<HistoryPage<ProgressEntry>> ProgressDeltasAsync(int slot, long since, int limit, CancellationToken ct)
        {
            if (DuringProgressRead != null) await DuringProgressRead();
            DuringProgressRead = null;
            return since == BrokenPageAt ? new HistoryPage<ProgressEntry>([], since, true) :
                Page(progressEvents, since, limit);
        }

        public Task<HistoryPage<WatchedItem>> WatchedDeltasAsync(int slot, long since, int limit, CancellationToken ct) =>
            Task.FromResult(Page(WatchEvents, since, limit));

        private static HistoryPage<T> Page<T>(List<HistoryDelta<T>> source, long since, int limit)
        {
            var items = source.Skip((int)since).Take(limit).ToArray();
            return new(items, since + items.Length, since + items.Length < source.Count);
        }

        public async Task PushProgressAsync(int slot, IReadOnlyList<ProgressEntry> entries, CancellationToken ct)
        {
            Batches.Add(entries.Count);
            if (FailBatch == Batches.Count) throw new IOException();
            foreach (var entry in entries)
            {
                Progress[entry.ProgressKey] = entry;
                progressEvents.Add(new(progressEvents.Count + 1, "upsert", entry));
            }
            if (DuringProgress != null) await DuringProgress();
            DuringProgress = null;
        }

        public Task DeleteProgressAsync(int slot, string key, CancellationToken ct)
        {
            if (Progress.Remove(key, out var item)) progressEvents.Add(new(progressEvents.Count + 1, "delete", item));
            return Task.CompletedTask;
        }

        public Task PushWatchedAsync(int slot, IReadOnlyList<WatchedItem> items, CancellationToken ct)
        {
            if (FailWatch) { FailWatch = false; throw new IOException(); }
            foreach (var item in items)
            {
                Watches[new(item.ContentId, item.Season, item.Episode)] = item;
                WatchEvents.Add(new(WatchEvents.Count + 1, "upsert", item));
            }
            if (LoseWatchReply) { LoseWatchReply = false; throw new IOException("Lost watched response"); }
            return Task.CompletedTask;
        }

        public Task DeleteWatchedAsync(int slot, IReadOnlyList<WatchedItem> items, CancellationToken ct)
        {
            foreach (var item in items)
                if (Watches.Remove(new(item.ContentId, item.Season, item.Episode)))
                    WatchEvents.Add(new(WatchEvents.Count + 1, "delete", item));
            return Task.CompletedTask;
        }
    }
}
