using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Playback;

namespace Nuvio.Tests.Playback;

public sealed class PlaybackProgressServiceTests : IDisposable
{
    private readonly DirectoryInfo preview = Directory.CreateTempSubdirectory("nuvio-playback-");
    private readonly PlaybackSession movie = new(1, "film", "film", "Été");
    private readonly TestClock clock = new();
    private PlaybackProgressService Open() => new(new JsonPlaybackProgressStore(preview.FullName), clock);
    private string ProfileFile => Path.Combine(preview.FullName, "playback-1.json");

    [Fact]
    public async Task LateCallbacksStayWithTheOpeningProfileAcrossRestarts()
    {
        var service = Open();
        var other = movie with { ProfileId = 2 };
        Assert.Equal(0, await service.ResumeAsync(movie, 0));
        await service.RecordAsync(other, 25_000, 180_000);
        var entry = await service.RecordAsync(movie, 60_000, 180_000);
        Assert.NotNull(entry);
        Assert.Equal(clock.Now, entry.LastUpdatedEpochMs);
        Assert.Equal(60_000, await Open().ResumeAsync(movie, 0));
        Assert.Equal(25_000, await Open().ResumeAsync(other, 0));

        Assert.Null(await service.RecordAsync(movie, 30_000, 30_000, isEnded: true));
        Assert.Equal(entry, Assert.Single(await Open().ListAsync(1)));
        await service.RecordAsync(movie, 0, 0, isEnded: true);
        Assert.Equal(0, await Open().ResumeAsync(movie, 0));
        Assert.True(Assert.Single(await Open().ListAsync(1)).IsCompleted);
        Assert.Equal(25_000, await Open().ResumeAsync(other, 0));
    }

    [Fact]
    public async Task LocalAndCatalogKeysHaveIndependentStorage()
    {
        var remote = movie with { IsCatalog = true };
        await Open().RecordAsync(movie, 42_000, 150_000);
        // Old local checkpoints predate the catalog discriminator.
        var existing = await File.ReadAllTextAsync(ProfileFile);
        await File.WriteAllTextAsync(ProfileFile, existing.Replace(",\"IsCatalog\":false", ""));
        await Open().RecordAsync(remote, 12_000, 150_000);
        Assert.Equal(42_000, await Open().ResumeAsync(movie, 0));
        Assert.Equal(12_000, await Open().ResumeAsync(remote, 0));
    }

    [Fact]
    public async Task ChangingProviderReusesTheOpaqueKeyWithoutReplacingAnUnrelatedAlias()
    {
        var store = new JsonPlaybackProgressStore(preview.FullName);
        var seed = new PlaybackProgress(movie, "opaque/key", 10_000, 180_000, 1, false);
        await store.UpsertAsync(1, _ => seed, CancellationToken.None);
        var other = movie with { ParentMetaId = "other" };
        await Open().RecordAsync(other, 40_000, 180_000);
        clock.Now++;
        var changed = movie with { VideoId = "new-source" };
        Assert.Equal(10_000, await Open().ResumeAsync(changed, 0));
        await Open().RecordAsync(changed, 75_000, 180_000);
        var entries = await Open().ListAsync(1);
        Assert.Collection(entries,
            first =>
            {
                Assert.Equal("opaque/key", first.ProgressKey);
                Assert.Equal(changed, first.Session);
                Assert.Equal(75_000, first.LastPositionMs);
            },
            second => Assert.Equal(other, second.Session));
    }

    [Fact]
    public async Task ConcurrentCheckpointsDoNotDropOtherEpisodes()
    {
        var episodes = Enumerable.Range(1, 8)
            .Select(number => movie with { SeasonNumber = 1, EpisodeNumber = number }).ToArray();
        await Task.WhenAll(episodes.Select(episode => Open().RecordAsync(episode, 30_000, 180_000)));
        Assert.Equal(episodes.Length, (await Open().ListAsync(1)).Count);
        Assert.Single(preview.GetFiles());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[null]")]
    [InlineData("[{}]")]
    public async Task InvalidDataIsNeverOverwritten(string malformed)
    {
        await File.WriteAllTextAsync(ProfileFile, malformed);
        await Assert.ThrowsAsync<InvalidDataException>(() => Open().RecordAsync(movie, 40_000, 180_000));
        Assert.Equal(malformed, await File.ReadAllTextAsync(ProfileFile));
        Assert.Single(preview.GetFiles());
    }

    [Fact]
    public async Task CanceledOrForeignUpdatesLeaveTheOriginalFileIntact()
    {
        var store = new JsonPlaybackProgressStore(preview.FullName);
        var entry = await Open().RecordAsync(movie, 10_000, 180_000);
        Assert.NotNull(entry);
        var before = await File.ReadAllBytesAsync(ProfileFile);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.UpsertAsync(1,
            _ => entry with { Session = movie with { ProfileId = 2 } }, CancellationToken.None));
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.UpsertAsync(1, _ =>
        {
            cancellation.Cancel();
            return entry with { LastPositionMs = 95_000 };
        }, cancellation.Token));
        Assert.Equal(before, await File.ReadAllBytesAsync(ProfileFile));
        Assert.Single(preview.GetFiles());
    }

    public void Dispose() => preview.Delete(recursive: true);

    private sealed class TestClock : TimeProvider
    {
        public long Now { get; set; } = 1_000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Now);
    }
}
