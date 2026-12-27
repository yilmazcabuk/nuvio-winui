using System.Runtime.CompilerServices;
using Nuvio.Application.Alignment;
using Nuvio.Domain.Alignment;
using Nuvio.Media.Alignment;

namespace Nuvio.Tests.Alignment;

public sealed class AlignmentTests : IDisposable
{
    private readonly DirectoryInfo profile = Directory.CreateTempSubdirectory();

    private static string Fixture([CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "Fixtures", "dialogue.mkv");

    public void Dispose() => profile.Delete(true);

    [Fact]
    public async Task EmbeddedCuesAndExternalSrtUseTheSameMediaTimeline()
    {
        var clip = Fixture();
        var selected = new AlignmentSelection(clip, 0, 2, null, 1, 0);
        var alignment = AlignmentServices.Create(profile.FullName);
        var result = await alignment.AnalyzeAsync(selected);
        Assert.NotNull(result);
        Assert.Equal(MatchSource.Embedded, result.Source);
        Assert.Equal(7, result.Match.Matches);
        Assert.Equal(1200, result.Match.Timeline.ShiftMs);
        Assert.False(await alignment.Model.InstalledAsync(default));

        var retimed = await alignment.RetimeAsync(result);
        var read = await AlignmentServices.ReadCuesAsync(retimed, null);
        Assert.Equal(7, read.Count);
        Assert.Equal(2200, read[0].StartMs);
        Assert.Equal("The sky is blue.", read[0].Text);
        Assert.Equal(3400, read[0].EndMs);
        var already = await alignment.AnalyzeAsync(selected with { ExternalSubtitle = retimed });
        Assert.True(already!.Match.WithinTolerance(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => alignment.RetimeAsync(result));
        alignment.ReleaseFiles();
        Assert.False(File.Exists(retimed));
        Assert.True(File.Exists(clip));
    }

    [Fact]
    public async Task InstalledDetectorAlignsSyntheticSpeechAndRejectsSilence()
    {
        var alignment = AlignmentServices.Create(profile.FullName);
        var selection = new AlignmentSelection(Fixture(), 0, 2, null, null, 0);
        await alignment.Model.InstallAsync(null, default);
        var result = await alignment.AnalyzeAsync(selection, speechOnly: true);
        Assert.NotNull(result);
        Assert.Equal(MatchSource.Speech, result.Source);
        Assert.InRange(result.Match.Timeline.ShiftMs, 1100, 1500);
        Assert.InRange(result.Match.Matches, 5, 7);
        Assert.Empty(await alignment.Model.DetectStartsAsync(new(0, new float[16_000 * 4]), default));
    }

    private sealed class Inline(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    [Fact]
    public async Task CancelledInstallationNeverPublishesAndCorruptWeightsCanBeRepaired()
    {
        var model = new LocalSpeechModel(profile.FullName);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.InstallAsync(new Inline(_ => cancel.Cancel()), cancel.Token));
        Assert.Empty(profile.EnumerateFiles());
        var progress = new List<int>();
        await model.InstallAsync(new Inline(progress.Add));
        Assert.Equal(100, progress.Last());
        Assert.Equal(progress.Order(), progress);
        Assert.True(await model.InstalledAsync());
        progress.Clear();
        await model.InstallAsync(new Inline(progress.Add));
        Assert.Equal([100], progress);
        var file = Assert.Single(profile.EnumerateFiles());
        using (var writer = file.OpenWrite()) writer.WriteByte(0);
        Assert.False(await model.InstalledAsync());
        await Assert.ThrowsAsync<AlignmentException>(() => model.DetectStartsAsync(new(0, new float[512])));
        await model.InstallAsync();
        Assert.True(await model.InstalledAsync());
        await model.RemoveAsync();
        Assert.False(await model.InstalledAsync());
    }

    [Fact]
    public async Task ReaderDoesNotFollowNetworkPaths()
    {
        await Assert.ThrowsAsync<AlignmentException>(() =>
            AlignmentServices.ReadCuesAsync("https://example.invalid/path.srt?token=private", null));
        await Assert.ThrowsAsync<AlignmentException>(() =>
            AlignmentServices.ReadCuesAsync(@"\\example.invalid\share\subtitles.srt", null));
        using var stopping = new CancellationTokenSource();
        stopping.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AlignmentServices.ReadCuesAsync(Fixture(), 1, stopping.Token));
    }

    [Fact]
    public void SlowDriftChangesBothEndsAndPreservesNonDialogueCues()
    {
        long[] input = [3000, 6400, 10300, 29200, 48000, 75900, 89000, 210000, 240800];
        var reference = input.Select(time => time * 24 / 25 + 1200).ToArray();
        var fit = DialogueMatcher.Match(input, reference, false);
        Assert.NotNull(fit);
        Assert.Equal(24d / 25, fit.Timeline.Rate);
        var notes = Assert.Single(fit.Timeline.Retime([new(5000, 6000, "[Music]")]));
        Assert.False(notes.IsDialogue);
        Assert.Equal(6000, notes.StartMs);
        Assert.Equal(6960, notes.EndMs);
        var clipped = Assert.Single(SubtitleTimeline.Delay(-2000).Retime(
            [new(300, 900, "Before"), new(1200, 2600, "Across")]));
        Assert.Equal(0, clipped.StartMs);
        Assert.Equal(600, clipped.EndMs);
    }

    [Fact]
    public void AmbiguousAndUnrelatedReferenceTracksNeverProduceACorrection()
    {
        long[] input = [3000, 6400, 10300, 14200, 18000, 25900, 29000];
        Assert.Null(DialogueMatcher.Match(input, [.. input, .. input.Select(time => time + 30000)], false));
        Assert.Null(DialogueMatcher.Match(input, [9300, 9630, 16000, 27200, 30100], true));
        Assert.Null(DialogueMatcher.Match(input, [], true));
    }
}
