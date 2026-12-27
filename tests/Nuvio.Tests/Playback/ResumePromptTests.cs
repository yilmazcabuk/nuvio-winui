using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Playback;

namespace Nuvio.Tests.Playback;

public sealed class ResumePromptTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nuvio-resume-");
    private static readonly PlaybackSession Episode = new(2, "show", "private-source-id", "Private title", 1, 2)
        { IsCatalog = true };

    private JsonResumePromptStore Open() => new(root.FullName);

    [Fact]
    public async Task RestartConsumesOnlyTheCurrentProfilesHintOnce()
    {
        var target = ResumeTarget.From(Episode);
        await Open().SaveAsync(target, default);
        var text = await File.ReadAllTextAsync(Assert.Single(root.GetFiles()).FullName);
        Assert.DoesNotContain("private", text, StringComparison.OrdinalIgnoreCase);
        Assert.Null(await new ResumePrompt(Open(), 1).ConsumeAsync(true));
        var results = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => new ResumePrompt(Open(), 2).ConsumeAsync(true)));
        Assert.Equal(target, Assert.Single(results.OfType<ResumeTarget>()));
        Assert.Null(await Open().TakeAsync(2, default));
    }

    [Fact]
    public async Task LateCloseCannotClearAnotherTitleAndOptOutDiscardsStaleHint()
    {
        var original = ResumeTarget.From(Episode);
        var another = ResumeTarget.From(Episode with { EpisodeNumber = 3 });
        await Open().SaveAsync(original, default);
        await Open().SaveAsync(another, default);
        await Open().ClearAsync(original, default);
        Assert.Equal(another, await Open().TakeAsync(2, default));
        await Open().SaveAsync(original, default);
        Assert.Null(await new ResumePrompt(Open(), 2).ConsumeAsync(false));
        Assert.Null(await new ResumePrompt(Open(), 2).ConsumeAsync(true));
    }

    [Fact]
    public async Task NewCheckpointReplacesACorruptHintWithoutReadingTheDamagedPayload()
    {
        var target = ResumeTarget.From(Episode);
        await Open().SaveAsync(target, default);
        var path = Assert.Single(root.GetFiles()).FullName;
        await File.WriteAllTextAsync(path, "[{");

        Assert.Null(await new ResumePrompt(Open(), 2).ConsumeAsync(true));
        await Open().SaveAsync(target, default);
        Assert.Equal(target, await Open().TakeAsync(2, default));
        Assert.Null(await Open().TakeAsync(2, default));
    }

    [Fact]
    public async Task CancellationBeforeConsumptionKeepsTheHint()
    {
        var target = ResumeTarget.From(Episode);
        await Open().SaveAsync(target, default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Open().TakeAsync(2, new(true)));
        Assert.Equal(target, await Open().TakeAsync(2, default));
    }

    [Fact]
    public void MatchingUsesProfileAndEpisodeEvenWhenTheProviderChangesVideoId()
    {
        var target = ResumeTarget.From(Episode);
        var saved = PlaybackProgress.Capture(Episode, 35000, 300000, false, 1)!;
        var card = new LibraryEntry(new("show", "series", "Title"), null, saved);
        Assert.True(target.Matches(card with { Progress = saved with { Session = Episode with { VideoId = "other" } } }));
        Assert.False(target.Matches(card with { Progress = saved.SetHidden(true) }));
        Assert.False(target.Matches(card with { Progress = saved with { IsCompleted = true } }));
        Assert.False(target.Matches(card with { Progress = null }));
        foreach (var wrong in new[] { Episode with { EpisodeNumber = 1 }, Episode with { ParentMetaId = "other" },
            Episode with { ProfileId = 1 }, Episode with { IsCatalog = false } })
            Assert.False(target.Matches(card with { Progress = saved with { Session = wrong } }));
    }

    public void Dispose() => root.Delete(recursive: true);
}
