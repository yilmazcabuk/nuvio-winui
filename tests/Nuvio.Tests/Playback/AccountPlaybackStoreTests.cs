using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Playback;

namespace Nuvio.Tests.Playback;

public sealed class AccountPlaybackStoreTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("nuvio-account-playback-");
    private static readonly PlaybackSession Film = new(1, "tt123", "tt123", "Movie") { IsCatalog = true };
    private JsonHistoryStore Store => new(directory.FullName);
    private PlaybackProgressService Service => new(new AccountPlaybackStore(Store, TimeProvider.System), TimeProvider.System);

    [Fact]
    public async Task PreviewRemainsUntouchedWhileNewEditsPersistWithPendingRevisions()
    {
        var previous = new PlaybackProgressService(new JsonPlaybackProgressStore(directory.FullName), TimeProvider.System);
        await previous.RecordAsync(Film, 5000, 150000);
        Assert.Equal(5000, await Service.ResumeAsync(Film, 150000));
        Assert.Equal(0, (await Store.ReadAsync(1, default)).Revision);
        await Service.RecordAsync(Film, 12000, 150000);
        await Service.MarkWatchedAsync(Film, true);
        var state = await Store.ReadAsync(1, default);
        Assert.Equal(2, state.Revision);
        Assert.Equal((2, 2), (state.Rows[0].ProgressRevision, state.Rows[0].WatchedRevision));
        Assert.Equal(5000, await previous.ResumeAsync(Film, 150000));
        Assert.Equal(0, await Service.ResumeAsync(Film, 150000));
        await Service.MarkWatchedAsync(Film, false);
        Assert.Equal(12000, await Service.ResumeAsync(Film, 150000));
        Assert.Empty(await Service.ListAsync(2));
    }

    [Fact]
    public async Task DamagedHistoryDoesNotFallBackToAnEarlierCopy()
    {
        var path = Path.Combine(directory.FullName, "history-1.json");
        await File.WriteAllTextAsync(path, "[]");
        await Assert.ThrowsAsync<InvalidDataException>(() => Service.RecordAsync(Film, 12000, 150000));
        Assert.Equal("[]", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task SyncLeaseExcludesAnotherUploaderButAllowsCheckpoints()
    {
        using (await Store.AcquireSyncAsync(1, default))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => Store.AcquireSyncAsync(1, default));
            await Service.RecordAsync(Film, 7000, 150000);
        }
        using var retry = await Store.AcquireSyncAsync(1, default);
        Assert.Equal(7000, await Service.ResumeAsync(Film, 150000));
    }

    public void Dispose() => directory.Delete(true);
}
