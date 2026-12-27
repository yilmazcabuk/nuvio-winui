using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Playback;
using Nuvio.Media.Player;

namespace Nuvio.Tests.Player;

[Collection(nameof(FlyleafEngineCollection))]
public sealed class LocalPlaybackJourneyTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-journey-");

    private (BrowseLibrary Library, PlaybackCoordinator Playback) OpenProfile(int slot)
    {
        var files = new LocalLibraryService(new JsonLocalLibraryStore(root.FullName));
        var progress = new PlaybackProgressService(new JsonPlaybackProgressStore(root.FullName), TimeProvider.System);
        return (new BrowseLibrary(files, progress, slot), new PlaybackCoordinator(progress, new FlyleafPlayerFactory()));
    }

    [Fact]
    public async Task RestartResumesAtTheLastSeekOnlyForTheProfileThatPlayed()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "resume.mp4");
        var (library, first) = OpenProfile(1);
        var video = await library.AddAsync(path);
        try
        {
            var player = await first.OpenAsync(library.LocalPlayback(video));
            player.SetPaused(true);
            await WaitAsync(player, state => state.IsReady && state.IsPaused && state.Duration.TotalSeconds >= 149);
            player.Seek(TimeSpan.FromSeconds(40));
            await WaitAsync(player, state => Math.Abs(state.Position.TotalSeconds - 40) < 0.5);
            await first.CheckpointAsync();
            player.Seek(TimeSpan.FromSeconds(62));
            await WaitAsync(player, state => Math.Abs(state.Position.TotalSeconds - 62) < 0.5);
        }
        finally { await first.CloseAsync(); }

        var (other, unused) = OpenProfile(2);
        await unused.CloseAsync();
        Assert.Empty(await other.LoadAsync([]));
        await other.AddAsync(path);
        Assert.Null(Assert.Single(await other.LoadAsync([])).Progress);

        var (restarted, second) = OpenProfile(1);
        try
        {
            var card = Assert.Single(LibraryQuery.ContinueWatching(await restarted.LoadAsync([])));
            Assert.Equal(video, card.File);
            Assert.InRange(card.Progress!.LastPositionMs, 61500, 62500);
            var resumed = await second.OpenAsync(restarted.LocalPlayback(card.File!));
            await WaitAsync(resumed, state => state.IsReady && state.Position.TotalSeconds is >= 61.5 and < 65);
            resumed.Seek(TimeSpan.FromSeconds(140));
            await WaitAsync(resumed, state => state.Position.TotalSeconds >= 139.5);
            await second.CheckpointAsync();
            resumed.Seek(resumed.Snapshot.Duration - TimeSpan.FromMilliseconds(500));
            await WaitAsync(resumed, state => state.IsEnded);
            await second.CheckpointAsync();
            await second.CheckpointAsync();
        }
        finally { await second.CloseAsync(); }

        Assert.Empty(LibraryQuery.ContinueWatching(await restarted.LoadAsync([])));
        var completed = Assert.Single(await restarted.LoadAsync([])).Progress!;
        Assert.True(completed.IsCompleted);
        Assert.Equal(1, completed.Watched?.PlayCount);
        Assert.Equal(completed.LastUpdatedEpochMs, completed.Watched?.LastWatchedEpochMs);

        var (reopened, third) = OpenProfile(1);
        try
        {
            var replay = await third.OpenAsync(reopened.LocalPlayback(video));
            replay.SetPaused(true);
            await WaitAsync(replay, state => state.IsReady && state.IsPaused && state.Position.TotalSeconds < 3);
            replay.Seek(TimeSpan.FromSeconds(25));
            await WaitAsync(replay, state => Math.Abs(state.Position.TotalSeconds - 25) < 0.5);
        }
        finally { await third.CloseAsync(); }

        var partial = Assert.Single(LibraryQuery.ContinueWatching(await reopened.LoadAsync([]))).Progress!;
        Assert.InRange(partial.LastPositionMs, 24_500, 25_500);
        Assert.Equal(completed.Watched, partial.Watched);
        Assert.Null(Assert.Single(await other.LoadAsync([])).Progress);
    }

    private static async Task WaitAsync(IVideoPlayer player, Func<PlaybackSnapshot, bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!ready(player.Snapshot))
        {
            Assert.Null(player.Snapshot.Error);
            await Task.Delay(20, timeout.Token);
        }
    }

    public void Dispose() => root.Delete(recursive: true);
}
