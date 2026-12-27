using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Playback;

namespace Nuvio.Tests.Playback;

public sealed class PlaybackHistoryEditsTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-history-");
    private readonly PlaybackSession movie = new(1, "film", "film", "Film") { IsCatalog = true };
    private readonly Clock clock = new();
    private JsonPlaybackProgressStore Store() => new(root.FullName);
    private PlaybackProgressService Open() => new(Store(), clock);

    [Fact]
    public async Task RepeatedManualMarksUseOneWatchWithoutInventingAPosition()
    {
        var episode = new PlaybackSession(1, "tt:42", "source:z", "Pilot", 0, 2) { IsCatalog = true };
        var marker = await Open().MarkWatchedAsync(episode, true);
        Assert.NotNull(marker);
        Assert.Equal("tt:42_s0e2", marker.ProgressKey);
        Assert.Equal(episode, marker.Session);
        Assert.Equal(0, marker.LastPositionMs);
        Assert.Equal(0, marker.DurationMs);
        Assert.True(marker.IsCompleted);
        Assert.Equal(new WatchedHistory(1, clock.Now), marker.Watched);
        clock.Now++;
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Open().MarkWatchedAsync(episode, true)));
        Assert.Equal(marker, Assert.Single(await Open().ListAsync(1)));
        await Open().MarkWatchedAsync(episode, false);
        await Open().MarkWatchedAsync(episode, true);
        Assert.Equal(marker, Assert.Single(await Open().ListAsync(1)));
        Assert.Empty(await Open().ListAsync(2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(180_000)]
    public async Task UndoManualCompletionRestoresOnlyGenuinePartialPlayback(long duration)
    {
        var partial = await Open().RecordAsync(movie, 21_000, duration);
        Assert.NotNull(partial);
        clock.Now++;
        var marked = await Open().MarkWatchedAsync(movie, true);
        Assert.NotNull(marked);
        Assert.Equal(0, await Open().ResumeAsync(movie, 0));
        Assert.Equal(1, marked.Watched?.PlayCount);
        Assert.Equal(partial.LastUpdatedEpochMs, marked.LastUpdatedEpochMs);
        var cleared = await Open().MarkWatchedAsync(movie, false);
        Assert.NotNull(cleared);
        Assert.Null(cleared.Watched);
        Assert.False(cleared.IsCompleted);
        Assert.Equal(marked.Watched, cleared.ClearedWatch);
        Assert.Equal(21_000, await Open().ResumeAsync(movie, 0));
        Assert.Equal(cleared, await Open().MarkWatchedAsync(movie, false));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(180_000)]
    public async Task ClearingAutomaticCompletionCannotResurrectAnEndPositionOrLosePlayCount(long duration)
    {
        await Open().RecordAsync(movie, 170_000, duration, isEnded: true);
        await Open().RecordAsync(movie, 15_000, duration);
        await Open().RecordAsync(movie, 170_000, duration, isEnded: true);
        var twice = Assert.Single(await Open().ListAsync(1));
        Assert.Equal(2, twice.Watched?.PlayCount);
        Assert.Equal(twice, await Open().MarkWatchedAsync(movie, true));
        await Open().MarkWatchedAsync(movie, false);
        var cleared = Assert.Single(await Open().ListAsync(1));
        Assert.Null(cleared.Watched);
        Assert.Equal(twice.Watched, cleared.ClearedWatch);
        Assert.False(cleared.IsCompleted);
        Assert.Null(cleared.ProgressPercent);
        Assert.Equal(0, await Open().ResumeAsync(movie, 0));

        await Open().RecordAsync(movie, 34_000, duration);
        var partial = Assert.Single(await Open().ListAsync(1));
        Assert.Null(partial.Watched);
        Assert.Equal(twice.Watched, partial.ClearedWatch);
        clock.Now++;
        await Open().RecordAsync(movie, 170_000, duration, isEnded: true);
        var replay = Assert.Single(await Open().ListAsync(1));
        Assert.Equal(new WatchedHistory(3, clock.Now), replay.Watched);
        Assert.Null(replay.ClearedWatch);
    }

    [Fact]
    public async Task HideAndRestorePreserveOpaqueEpisodeKeysAndLeaveOtherIdentitiesAlone()
    {
        var original = new PlaybackSession(1, "show", "shared", "Seven", 1, 7) { IsCatalog = true };
        var seed = new PlaybackProgress(original, "opaque/key", 36_000, 180_000, 500, false,
            Watched: new WatchedHistory(2, 200));
        await Store().UpsertAsync(1, _ => seed, default);
        var others = new[]
        {
            original with { ProfileId = 2 }, original with { EpisodeNumber = 8 },
            original with { IsCatalog = false }, original with { ParentMetaId = "other" }
        };
        foreach (var other in others) await Open().RecordAsync(other, 15_000, 180_000);

        var changedSource = original with { VideoId = "new" };
        await Open().SetHiddenAsync(changedSource, true);
        var hidden = await Open().SetHiddenAsync(changedSource, true);
        Assert.Equal(seed with { HistoryOnly = true }, hidden);
        Assert.Equal(0, await Open().ResumeAsync(changedSource, 0));
        var card = new LibraryEntry(new LibraryTitle("show", "series", "Example"), null, hidden);
        Assert.Empty(LibraryQuery.ContinueWatching([card]));
        Assert.True(card.WasWatched);
        var restored = await Open().SetHiddenAsync(changedSource, false);
        Assert.Equal(seed, restored);
        Assert.Single(LibraryQuery.ContinueWatching([card with { Progress = restored }]));
        Assert.Equal(36_000, await Open().ResumeAsync(changedSource, 0));

        var cleared = await Open().MarkWatchedAsync(changedSource, false);
        Assert.NotNull(cleared);
        Assert.Equal(seed.Session, cleared.Session);
        Assert.Equal(seed.ProgressKey, cleared.ProgressKey);
        Assert.Equal(36_000, await Open().ResumeAsync(original, 0));
        Assert.False((card with { Progress = cleared }).WasWatched);
        foreach (var other in others) Assert.Equal(15_000, await Open().ResumeAsync(other, 0));
        Assert.Equal(4, (await Open().ListAsync(1)).Count);
    }

    [Fact]
    public async Task NewPlaybackRestoresHiddenProgressOnlyAfterAValidCheckpoint()
    {
        await Open().RecordAsync(movie, 12_000, 180_000);
        await Open().SetHiddenAsync(movie, true);
        Assert.Null(await Open().RecordAsync(movie, 0, 180_000));
        Assert.True(Assert.Single(await Open().ListAsync(1)).HistoryOnly);
        await Open().RecordAsync(movie, 7_000, 180_000);
        Assert.False(Assert.Single(await Open().ListAsync(1)).HistoryOnly);
        Assert.Equal(7_000, await Open().ResumeAsync(movie, 0));
    }

    [Fact]
    public async Task MissingAndCancelledEditsDoNotCreatePhantomEntries()
    {
        Assert.Null(await Open().SetHiddenAsync(movie, true));
        Assert.Null(await Open().SetHiddenAsync(movie, false));
        Assert.Null(await Open().MarkWatchedAsync(movie, false));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Open().MarkWatchedAsync(movie, true, cancellation.Token));
        Assert.Empty(root.GetFiles());
    }

    [Fact]
    public async Task StoreRejectsRetargetingAnEditAndCanceledChangesRemainInvisible()
    {
        var saved = await Open().RecordAsync(movie, 30_000, 180_000);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Store().UpdateAsync(movie, value => value with { ProgressKey = "other" }, default));
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store().UpdateAsync(movie, value =>
        {
            cancellation.Cancel();
            return value.SetHidden(true);
        }, cancellation.Token));
        Assert.Equal(saved, Assert.Single(await Open().ListAsync(1)));
        Assert.Single(root.GetFiles());
    }

    public void Dispose() => root.Delete(recursive: true);

    private sealed class Clock : TimeProvider
    {
        public long Now { get; set; } = 1_000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Now);
    }
}
