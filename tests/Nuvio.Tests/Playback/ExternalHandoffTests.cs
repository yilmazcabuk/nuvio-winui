using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Storage;
using Nuvio.Windows.Integration;

namespace Nuvio.Tests.Playback;

public sealed partial class PlaybackCoordinatorTests
{
    private const string Video = @"D:\Shared\Film #1.mkv";
    private static readonly PlaybackRequest Local = new(new(2, Video, Video, "Film"), Video);

    [Fact]
    public async Task LateResultRetainsTheOriginalAccountSlotAndOpaqueKeyAcrossRestart()
    {
        var root = Directory.CreateTempSubdirectory("nuvio-handoff-");
        try
        {
            string DirectoryFor(string account) => ProfileDirectory.ForAccount(
                root.FullName, "https://fixture.invalid", account, "second");
            PlaybackProgressService Service(string account) =>
                new(new AccountPlaybackStore(new JsonHistoryStore(DirectoryFor(account)), TimeProvider.System),
                    TimeProvider.System);

            var original = new JsonHistoryStore(DirectoryFor("first"));
            const string opaque = " opaque #2/重播 ";
            await original.EditAsync(2, state => state.Edit(
                new PlaybackProgress(Local.Session, opaque, 24_000, 180_000, 1, false), 1), default);
            var player = new PlaybackCoordinator(Service("first"), factory);
            await player.OpenAsync(Local);
            var launch = await player.PrepareHandoffAsync(Local);
            var picker = new Picker(true);
            Assert.True(await launch!.OpenAsync(picker));
            Assert.Equal(Video, picker.Path);
            Assert.Equal(60_000, await Service("first").ResumeAsync(Local.Session, 0));
            await player.CloseAsync();

            await Service("other").RecordAsync(Local.Session, 32_000, 180_000);
            await picker.FinishAsync(new(75_000, 180_000));
            await picker.FinishAsync(new(180_000, 180_000, true));
            var restarted = Service("first");
            Assert.Empty(await restarted.ListAsync(1));
            Assert.Equal(75_000, await restarted.ResumeAsync(Local.Session, 0));
            Assert.Equal(32_000, await Service("other").ResumeAsync(Local.Session, 0));
            var row = Assert.Single((await original.ReadAsync(2, default)).Rows);
            Assert.Equal(opaque, row.Value.ProgressKey);
            Assert.Equal(0, row.WatchedRevision);
            Assert.Equal(0, row.ProgressRevision);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task MissingLocalFileKeepsItsCheckpointWithoutOpeningTheShell()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.mp4");
        var request = new PlaybackRequest(new(2, missing, missing, "Missing"), missing);
        var player = Create();
        await player.OpenAsync(request);
        var launch = await player.PrepareHandoffAsync(request);
        await Assert.ThrowsAsync<FileNotFoundException>(() => launch!.OpenAsync(new VideoFileLauncher(0)));
        await player.CloseAsync();
        Assert.Equal([60_000L], store.Writes);
    }

    [Fact]
    public async Task PickerCancellationCannotArmAnExternalCallback()
    {
        var player = Create();
        await player.OpenAsync(Local);
        Assert.Null(await player.PrepareHandoffAsync(Request));
        Assert.Null(await player.PrepareHandoffAsync(new(Local.Session with { ProfileId = 1 }, Video)));
        var launch = await player.PrepareHandoffAsync(Local);
        var picker = new Picker(false);
        Assert.False(await launch!.OpenAsync(picker));
        Assert.False(await launch.OpenAsync(new Picker(true)));
        await picker.FinishAsync(new(120_000, 180_000));
        await player.CloseAsync();
        Assert.Equal([60_000L], store.Writes);
    }

    [Fact]
    public async Task HandoffReusesTheCheckpointWithoutAnotherProfileRead()
    {
        var player = Create();
        await player.OpenAsync(Local);
        await player.CheckpointAsync();
        store.HoldRead = true;
        try
        {
            var launch = await player.PrepareHandoffAsync(Local).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(launch);
        }
        finally
        {
            store.HoldRead = false;
            await player.CloseAsync();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANewCheckpointWinsOverAStaleExternalCompletion(bool hadCheckpoint)
    {
        var player = Create();
        await player.OpenAsync(Local);
        if (!hadCheckpoint)
            factory.Player.Snapshot = factory.Player.Snapshot with { Position = TimeSpan.Zero };
        var picker = new Picker(true);
        Assert.True(await (await player.PrepareHandoffAsync(Local))!.OpenAsync(picker));
        await player.CloseAsync();
        await new PlaybackProgressService(store, TimeProvider.System).RecordAsync(Local.Session, 80_000, 180_000);
        await picker.FinishAsync(new(180_000, 180_000, true));
        Assert.Equal(80_000, store.Current!.LastPositionMs);
        Assert.False(store.Current.IsCompleted);
    }

    [Fact]
    public async Task HandoffBeforeFirstCheckpointCanReportOneCompletePlay()
    {
        var player = Create();
        await player.OpenAsync(Local);
        factory.Player.Snapshot = factory.Player.Snapshot with { Position = TimeSpan.Zero };
        var picker = new Picker(true);
        Assert.True(await (await player.PrepareHandoffAsync(Local))!.OpenAsync(picker));
        await player.CloseAsync();
        await picker.FinishAsync(new(180_000, 180_000, true));
        await picker.FinishAsync(new(180_000, 180_000, true));
        Assert.Equal(1, store.Current!.Watched!.PlayCount);
        Assert.Single(store.Writes);
    }

    private sealed class Picker(bool launched) : IVideoFileLauncher
    {
        public string? Path { get; private set; }
        private Func<ExternalPosition, Task>? report;

        public Task<bool> ChoosePlayerAsync(string path, Func<ExternalPosition, Task> onFinished)
        {
            Path = path;
            report = onFinished;
            return Task.FromResult(launched);
        }

        public Task FinishAsync(ExternalPosition position) => report!(position);
    }
}
