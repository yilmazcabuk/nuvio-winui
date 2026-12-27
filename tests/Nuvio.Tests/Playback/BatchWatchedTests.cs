using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Playback;

namespace Nuvio.Tests.Playback;

public sealed class BatchWatchedTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestoreEachSeriesOnceOnlyAfterAllMarksCommit(bool account)
    {
        var root = Directory.CreateTempSubdirectory("nuvio-batch-");
        try
        {
            var clock = new Clock();
            var restore = new Restorer();
            IPlaybackProgressStore store = account
                ? new AccountPlaybackStore(new JsonHistoryStore(root.FullName), clock)
                : new JsonPlaybackProgressStore(root.FullName);
            var edits = new PlaybackProgressService(store, clock, restore);
            var first = new PlaybackSession(1, "show-1", "1", "E1", 1, 1) { IsCatalog = true };
            var second = first with { EpisodeNumber = 2, VideoId = "2" };
            var other = first with { ParentMetaId = "show-2" };
            var movie = new PlaybackSession(1, "film", "film", "Film") { IsCatalog = true };
            await Assert.ThrowsAsync<ArgumentException>(() =>
                edits.MarkWatchedBatchAsync([first, other with { ProfileId = 2 }]));
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                edits.MarkWatchedBatchAsync([first, movie with { ParentMetaId = first.DefaultProgressKey() }]));
            Assert.Empty(await edits.ListAsync(1));
            Assert.Empty(restore.Batches);
            await edits.MarkWatchedBatchAsync([first, second, other, movie, first]);
            Assert.Equal(["show-1", "show-2"], Assert.Single(restore.Batches));
            var saved = await edits.ListAsync(1);
            Assert.Equal(4, saved.Count);
            Assert.All(saved, item => Assert.Equal(new WatchedHistory(1, 1000), item.Watched));
            await edits.MarkWatchedAsync(first, false);
            Assert.Single(restore.Batches);
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedPreferenceWriteLeavesTheCommittedMarkReadyToSync(bool tooManyPending)
    {
        var root = Directory.CreateTempSubdirectory("nuvio-watched-");
        try
        {
            var clock = new Clock();
            var history = new JsonHistoryStore(root.FullName);
            var restore = new Restorer { Failure = tooManyPending ? new InvalidDataException() : new IOException() };
            var edits = new PlaybackProgressService(new AccountPlaybackStore(history, clock), clock, restore);
            var episode = new PlaybackSession(1, "show-1", "1", "E1", 1, 1) { IsCatalog = true };

            var warning = await Assert.ThrowsAsync<NextUpRestoreException>(() => edits.MarkWatchedAsync(episode, true));
            Assert.Same(restore.Failure, warning.InnerException);
            var committed = Assert.Single((await history.ReadAsync(1, default)).Rows);
            Assert.True(committed.WatchedRevision > 0);
            Assert.True(committed.Value.IsCompleted);
            Assert.Equal(new WatchedHistory(1, 1000), committed.Value.Watched);

            restore.Failure = null;
            await edits.MarkWatchedAsync(episode, true);
            Assert.Equal(committed, Assert.Single((await history.ReadAsync(1, default)).Rows));
            Assert.Equal(["show-1"], Assert.Single(restore.Batches));
        }
        finally { root.Delete(true); }
    }

    private sealed class Restorer : INextUpRestorer
    {
        public Exception? Failure { get; set; }
        public List<IReadOnlyList<string>> Batches { get; } = [];
        public Task RestoreNextUpAsync(IReadOnlyList<string> seriesIds, CancellationToken ct)
        {
            if (Failure != null) return Task.FromException(Failure);
            Batches.Add(seriesIds);
            return Task.CompletedTask;
        }
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(1000);
    }
}
