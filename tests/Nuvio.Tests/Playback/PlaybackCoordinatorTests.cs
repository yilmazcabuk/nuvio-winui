using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Tests.Playback;

public sealed partial class PlaybackCoordinatorTests
{
    private readonly PlaybackSession session = new(2, "film", "selected-source", "Film");
    private readonly MemoryStore store = new();
    private readonly Factory factory = new();
    private const string Source = "https://media.example/clip?token=transient";
    private PlaybackRequest Request => new(session, Source);

    private PlaybackCoordinator Create() => new(new PlaybackProgressService(store, TimeProvider.System), factory);

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 1)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 1)]
    public async Task OnlyClosingInsideThePlayerLeavesALaunchHint(bool exiting, bool paused, int writes)
    {
        var hints = new Hints();
        var prompt = new ResumePrompt(hints, 2);
        var player = new PlaybackCoordinator(new(store, TimeProvider.System), factory, prompt);
        await player.OpenAsync(Request);
        if (paused)
        {
            await player.CheckpointAsync();
            factory.Player.Snapshot = factory.Player.Snapshot with { Position = TimeSpan.FromSeconds(73) };
            await player.CheckpointAsync();
        }
        await player.CloseAsync(exiting);
        Assert.Equal(!paused, player.SavedOnClose);
        Assert.Equal(writes, hints.Writes);
        Assert.Equal(exiting ? ResumeTarget.From(session) : null, await prompt.ConsumeAsync(true));
        Assert.Null(await prompt.ConsumeAsync(true));
    }

    [Fact]
    public async Task OptionalPromptStorageFailureDoesNotLosePlaybackOrItsCheckpoint()
    {
        var prompt = new ResumePrompt(new Hints { Broken = true }, 2);
        var player = new PlaybackCoordinator(new(store, TimeProvider.System), factory, prompt);
        await player.OpenAsync(Request);
        Assert.True(await player.CheckpointAsync());
        await player.CloseAsync();
        Assert.Null(await prompt.ConsumeAsync(true));
        Assert.Equal(1, factory.Player.Disposals);
        Assert.Single(store.Writes);
    }

    private sealed class Hints : IResumePromptStore
    {
        private ResumeTarget? saved;
        public int Writes { get; private set; }
        public bool Broken { get; init; }

        public Task SaveAsync(ResumeTarget target, CancellationToken ct)
        {
            if (Broken) throw new IOException();
            Writes++;
            saved = target;
            return Task.CompletedTask;
        }

        public Task ClearAsync(ResumeTarget target, CancellationToken ct)
        {
            if (Broken) throw new UnauthorizedAccessException();
            if (saved == target) saved = null;
            return Task.CompletedTask;
        }

        public Task<ResumeTarget?> TakeAsync(int profileId, CancellationToken ct)
        {
            if (Broken) throw new InvalidDataException();
            return Task.FromResult(Interlocked.Exchange(ref saved, null));
        }
    }

    [Fact]
    public async Task OpenRestoresTheOwningProfileThenStopsUsingTheCallersToken()
    {
        var coordinator = Create();
        store.Current = new PlaybackProgress(session, "opaque", 32_500, 180_000, 1, false);
        using var source = new CancellationTokenSource();
        Assert.Same(factory.Player, await coordinator.OpenAsync(Request, source.Token));
        source.Cancel();
        Assert.Equal((Source, TimeSpan.FromMilliseconds(32_500)), factory.Request);
        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.OpenAsync(Request));
        await coordinator.CloseAsync();
        Assert.Equal("opaque", store.Current.ProgressKey);
        Assert.Equal("selected-source", store.Current.Session.VideoId);
        Assert.DoesNotContain("transient", Request.ToString()!);
        Assert.Equal(2, store.Current.Session.ProfileId);
        Assert.Equal(60_000, store.Current.LastPositionMs);
        Assert.Equal(1, factory.Player.Disposals);
    }

    [Fact]
    public async Task PartyWaitsPausedAtZeroWithoutLoadingOrOverwritingAPersonalResume()
    {
        var coordinator = Create();
        store.Current = new PlaybackProgress(session, "opaque", 32_500, 180_000, 1, false);
        store.HoldRead = true;
        factory.Player.Snapshot = factory.Player.Snapshot with { Position = TimeSpan.Zero };
        var player = await coordinator.OpenAsync(Request.ForParty()).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal((Source, TimeSpan.Zero), factory.Request);
        Assert.True(player.Snapshot.IsPaused);
        await coordinator.CloseAsync();
        Assert.Empty(store.Writes);
        Assert.Equal(32_500, store.Current.LastPositionMs);
    }

    [Fact]
    public async Task CloseDuringResumeLookupCancelsOpeningBeforeCreatingAPlayer()
    {
        var coordinator = Create();
        store.HoldRead = true;
        var opening = coordinator.OpenAsync(Request);
        await coordinator.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        Assert.Null(factory.Request);
        Assert.Empty(store.Writes);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => coordinator.OpenAsync(Request));
    }

    [Fact]
    public async Task CancelingDuringCreationReleasesTheUnpublishedPlayer()
    {
        var coordinator = Create();
        using var source = new CancellationTokenSource();
        factory.OnCreate = source.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coordinator.OpenAsync(Request, source.Token));
        await coordinator.CloseAsync();
        Assert.Equal(1, factory.Player.Disposals);
        Assert.Empty(store.Writes);
    }

    [Fact]
    public async Task LoadingOrFailedSnapshotsDoNotOverwriteResume()
    {
        var coordinator = Create();
        await coordinator.OpenAsync(Request);
        var player = factory.Player;
        player.Snapshot = player.Snapshot with { IsReady = false };
        await coordinator.CheckpointAsync();
        player.Snapshot = player.Snapshot with { IsReady = true, IsEnded = true, Error = "failed" };
        await coordinator.CloseAsync();
        Assert.Empty(store.Writes);
        Assert.Equal(1, player.Disposals);
    }

    [Fact]
    public async Task AnIgnoredStartingPositionDoesNotOverwriteProgressOrArmALaunchHint()
    {
        var original = store.Current = new PlaybackProgress(session, "opaque", 35_000, 180_000, 5, false);
        var hints = new Hints();
        var coordinator = new PlaybackCoordinator(new(store, TimeProvider.System), factory, new ResumePrompt(hints, 2));
        await coordinator.OpenAsync(Request);
        var player = factory.Player;
        player.Snapshot = player.Snapshot with { Position = TimeSpan.FromMilliseconds(2500) };
        Assert.False(await coordinator.CheckpointAsync());
        player.Snapshot = player.Snapshot with { Position = TimeSpan.FromSeconds(7), IsEnded = true };
        await coordinator.CloseAsync(exitingApp: true);
        Assert.Empty(store.Writes);
        Assert.Same(original, store.Current);
        Assert.Equal(0, hints.Writes);
        Assert.Equal(1, player.Disposals);
    }

    [Theory]
    [InlineData(false, 35_000)]
    [InlineData(true, 11_000)]
    public async Task CatchingUpOrExplicitlyRewindingEnablesTheFirstCheckpoint(bool seek, long position)
    {
        store.Current = new PlaybackProgress(session, "opaque", 35_000, 180_000, 5, false);
        var coordinator = Create();
        await coordinator.OpenAsync(Request);
        var player = factory.Player;
        player.Snapshot = player.Snapshot with { Position = TimeSpan.FromSeconds(1) };
        Assert.False(await coordinator.CheckpointAsync());
        player.Snapshot = player.Snapshot with { Position = TimeSpan.FromMilliseconds(position), HasUserSeek = seek };
        Assert.True(await coordinator.CheckpointAsync());
        await coordinator.CloseAsync();
        Assert.Equal([position], store.Writes);
        Assert.Equal("opaque", store.Current.ProgressKey);
    }

    [Fact]
    public async Task OverlappingCloseWaitsForThePendingWriteThenSavesCompletionOnce()
    {
        var coordinator = Create();
        await coordinator.OpenAsync(Request);
        store.ReleaseWrite = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkpoint = coordinator.CheckpointAsync();
        factory.Player.Snapshot = factory.Player.Snapshot with { IsEnded = true };
        var first = coordinator.CloseAsync();
        var second = coordinator.CloseAsync();
        var late = coordinator.CheckpointAsync();
        Assert.Same(first, second);
        Assert.False(first.IsCompleted);
        Assert.Equal(0, factory.Player.Disposals);
        store.ReleaseWrite.SetResult();
        await Task.WhenAll(checkpoint, first, second, late).WaitAsync(TimeSpan.FromSeconds(5));
        await coordinator.CheckpointAsync();
        Assert.Equal([60_000L, 180_000L], store.Writes);
        Assert.True(store.Current?.IsCompleted);
        Assert.Equal(1, store.Current?.Watched?.PlayCount);
        Assert.Equal(1, factory.Player.Disposals);
    }

    [Fact]
    public async Task PausedTicksAndCompletionCallbacksDoNotRewriteHistory()
    {
        var coordinator = Create();
        var player = factory.Player;
        await coordinator.OpenAsync(Request);
        player.Snapshot = player.Snapshot with { IsPaused = true };
        Assert.True(await coordinator.CheckpointAsync());
        player.Snapshot = player.Snapshot with { Volume = 42 };
        Assert.False(await coordinator.CheckpointAsync());
        player.Snapshot = player.Snapshot with { Position = TimeSpan.FromSeconds(165) };
        Assert.True(await coordinator.CheckpointAsync());
        player.Snapshot = player.Snapshot with { Position = TimeSpan.FromSeconds(180), IsEnded = true };
        await coordinator.CloseAsync();
        Assert.Equal([60_000L, 180_000L], store.Writes);
        Assert.Equal(1, store.Current?.Watched?.PlayCount);
    }

    [Fact]
    public async Task SamePlayerCountsAnotherCompletionAfterResumablePlayback()
    {
        var coordinator = Create();
        var player = factory.Player;
        await coordinator.OpenAsync(Request);
        player.Snapshot = player.Snapshot with { IsEnded = true };
        await coordinator.CheckpointAsync();
        var first = store.Current!.Watched;
        Assert.Equal(1, first?.PlayCount);

        // A decoder can briefly report position zero when it resets after EOF.
        player.Snapshot = player.Snapshot with { IsEnded = false, Position = TimeSpan.Zero };
        await coordinator.CheckpointAsync();
        player.Snapshot = player.Snapshot with { IsEnded = true };
        await coordinator.CheckpointAsync();
        Assert.Single(store.Writes);
        player.Snapshot = player.Snapshot with { IsEnded = false, Position = TimeSpan.FromSeconds(30) };
        await coordinator.CheckpointAsync();
        Assert.False(store.Current.IsCompleted);
        Assert.Equal(first, store.Current.Watched);
        player.Snapshot = player.Snapshot with { IsEnded = true };
        await coordinator.CheckpointAsync();
        await coordinator.CloseAsync();
        Assert.Equal([180_000L, 30_000L, 180_000L], store.Writes);
        Assert.Equal(2, store.Current.Watched?.PlayCount);
    }

    [Fact]
    public async Task ReopenedPlayerCanFinishBeforeItsFirstTimerTick()
    {
        store.Current = new PlaybackProgress(session, "original", 180_000, 180_000, 5, true);
        var coordinator = Create();
        await coordinator.OpenAsync(Request);
        Assert.Equal((Source, TimeSpan.Zero), factory.Request);
        factory.Player.Snapshot = factory.Player.Snapshot with { IsEnded = true };
        store.FailWrite = true;
        await Assert.ThrowsAsync<IOException>(coordinator.CheckpointAsync);
        store.FailWrite = false;
        await coordinator.CloseAsync();
        Assert.Single(store.Writes);
        Assert.Equal(2, store.Current.Watched?.PlayCount);
        Assert.Equal("original", store.Current.ProgressKey);
    }

    [Fact]
    public async Task FailedCheckpointIsRetriedOnClose()
    {
        var coordinator = Create();
        await coordinator.OpenAsync(Request);
        store.FailWrite = true;
        await Assert.ThrowsAsync<IOException>(coordinator.CheckpointAsync);
        store.FailWrite = false;
        await coordinator.CloseAsync();
        Assert.Equal([60_000L], store.Writes);
    }

    [Fact]
    public async Task FinalStorageFailureStillReleasesThePlayerExactlyOnce()
    {
        var coordinator = Create();
        await coordinator.OpenAsync(Request);
        store.FailWrite = true;
        await Assert.ThrowsAsync<IOException>(coordinator.CloseAsync);
        await Assert.ThrowsAsync<IOException>(coordinator.CloseAsync);
        Assert.Equal(1, factory.Player.Disposals);
    }

    private sealed class MemoryStore : IPlaybackProgressStore
    {
        public PlaybackProgress? Current { get; set; }
        public List<long> Writes { get; } = [];
        public bool HoldRead { get; set; }
        public bool FailWrite { get; set; }
        public TaskCompletionSource? ReleaseWrite { get; set; }

        public async Task<IReadOnlyList<PlaybackProgress>> ReadAsync(int profileId, CancellationToken cancellationToken)
        {
            if (HoldRead) await Task.Delay(Timeout.Infinite, cancellationToken);
            return Current?.Session.ProfileId == profileId ? [Current] : [];
        }

        public async Task<PlaybackProgress> UpsertAsync(
            int profileId, Func<IReadOnlyList<PlaybackProgress>, PlaybackProgress> select,
            CancellationToken cancellationToken)
        {
            if (FailWrite) throw new IOException();
            if (ReleaseWrite is not null) await ReleaseWrite.Task;
            Current = select(await ReadAsync(profileId, cancellationToken));
            Writes.Add(Current.LastPositionMs);
            return Current;
        }

        public async Task<IReadOnlyList<PlaybackProgress>> UpsertManyAsync(int profileId,
            Func<IReadOnlyList<PlaybackProgress>, IReadOnlyList<PlaybackProgress>> select, CancellationToken ct) =>
            [await UpsertAsync(profileId, entries => select(entries).Single(), ct)];
    }

    private sealed class Factory : IVideoPlayerFactory
    {
        public FakePlayer Player { get; } = new();
        public (string, TimeSpan)? Request { get; private set; }
        public Action? OnCreate { get; set; }

        public IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage)
        {
            Request = (source, start);
            OnCreate?.Invoke();
            return Player;
        }
    }

    private sealed class FakePlayer : IVideoPlayer
    {
        public PlaybackSnapshot Snapshot { get; set; } =
            new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3), true, false, false, 100, null);
        public int Disposals { get; private set; }
        public int Width => 1;
        public int Height => 1;
        public bool TryCopyFrame(Span<byte> destination) => false;
        public void SetPaused(bool paused) => Snapshot = Snapshot with { IsPaused = paused };
        public void Seek(TimeSpan position) => throw new NotSupportedException();
        public void SetVolume(double volume) => Snapshot = Snapshot with { Volume = volume };

        public void Dispose() => Disposals++;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
