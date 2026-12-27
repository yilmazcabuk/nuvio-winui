using Nuvio.Application.Alignment;
using Nuvio.Domain.Alignment;
using Nuvio.Media.Alignment;

namespace Nuvio.Tests.Alignment;

public sealed class WorkflowTests
{
    private static readonly AlignmentSelection Selection = new("video", 0, 2, null, null, 0);
    private static readonly TimedCue[] Cues = [.. new long[] { 1000, 3700, 8100, 10500, 15100, 18700, 22000 }
        .Select(start => new TimedCue(start, start + 1100, "Test"))];

    private sealed class Stub : IAlignmentMedia, ISpeechModel
    {
        public TaskCompletionSource<CueSample> Captions { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool IncludeReferences { get; private set; }
        public int AudioReads { get; private set; }
        public bool Installed { get; set; } = true;
        public long[] Speech { get; set; } = [];

        public Task<CueSample> CaptionsAsync(AlignmentSelection selection, bool includeReferences, CancellationToken ct)
        {
            IncludeReferences = includeReferences;
            return Captions.Task;
        }

        public Task<AudioSample> AudioAsync(AlignmentSelection selection, CancellationToken ct)
        {
            AudioReads++;
            return Task.FromResult(new AudioSample(0, new float[16_000 * 25]));
        }

        public Task<string> SaveAsync(IReadOnlyList<TimedCue> cues, CancellationToken ct) => throw new NotSupportedException();
        public void ReleaseFiles() { }
        public Task<bool> InstalledAsync(CancellationToken ct) => Task.FromResult(Installed);
        public Task InstallAsync(IProgress<int>? progress, CancellationToken ct) => throw new NotSupportedException();
        public Task RemoveAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<long>> DetectStartsAsync(AudioSample sample, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<long>>(Speech);
    }

    [Fact]
    public async Task AutomaticSpeechFallbackAccountsForCurrentAudioDelay()
    {
        var stub = new Stub { Speech = Cues.Select(c => c.StartMs + 500).ToArray() };
        stub.Captions.SetResult(new(Cues, []));
        var workflow = new SubtitleAlignment(stub, stub);
        var result = await workflow.AnalyzeAsync(Selection with { AudioDelayMs = 200 });
        Assert.True(stub.IncludeReferences);
        Assert.NotNull(result);
        Assert.Equal(MatchSource.Speech, result.Source);
        Assert.Equal(700, result.Match.Timeline.ShiftMs);
        Assert.True(result.Match.WithinTolerance(100, 600));
        Assert.False(result.Match.WithinTolerance(100, 500));
        Assert.Equal(600, SubtitleTimeline.Adjust(700, -100));
        Assert.Equal(1100, SubtitleTimeline.Adjust(600, 500));
        Assert.Equal(0, SubtitleTimeline.Adjust(1100, 0));
        Assert.Equal(-60_000, SubtitleTimeline.Adjust(-59_800, -500));
    }

    [Fact]
    public async Task EquallyPlausibleConflictingReferencesRequireIndependentEvidence()
    {
        var stub = new Stub();
        var shifted = SubtitleTimeline.Delay(3500).Retime(Cues);
        stub.Captions.SetResult(new(Cues, [Cues, shifted]));
        var workflow = new SubtitleAlignment(stub, stub);
        Assert.Null(await workflow.AnalyzeAsync(Selection));
        Assert.Equal(1, stub.AudioReads);
    }

    [Fact]
    public async Task ExplicitReferenceMismatchNeverRunsSpeech()
    {
        var stub = new Stub();
        stub.Captions.SetResult(new(Cues, [[new TimedCue(1000, 1500, "Single")]]));
        var workflow = new SubtitleAlignment(stub, stub);
        Assert.Null(await workflow.AnalyzeAsync(Selection with { ReferenceId = 3 }));
        Assert.Equal(0, stub.AudioReads);
        Assert.Null(await workflow.AnalyzeAsync(Selection, speechOnly: true));
        Assert.False(stub.IncludeReferences);
        stub.Installed = false;
        await Assert.ThrowsAsync<AlignmentException>(() => workflow.AnalyzeAsync(Selection));
        Assert.Equal(1, stub.AudioReads);
    }

    [Fact]
    public async Task ReplacedCancelledAndClosedAnalysesCannotReturnStaleTiming()
    {
        var stub = new Stub();
        var workflow = new SubtitleAlignment(stub, stub);
        var replaced = workflow.AnalyzeAsync(Selection);
        var closed = workflow.AnalyzeAsync(Selection);
        workflow.ReleaseFiles();
        using var cancel = new CancellationTokenSource();
        var stopped = workflow.AnalyzeAsync(Selection, ct: cancel.Token);
        cancel.Cancel();
        stub.Captions.SetResult(new(Cues, [Cues]));
        foreach (var task in new[] { replaced, closed, stopped })
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(0, stub.AudioReads);
        var result = await workflow.AnalyzeAsync(Selection);
        Assert.NotNull(result);
        workflow.ReleaseFiles();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => workflow.RetimeAsync(result));
    }

    [Theory]
    [InlineData(".srt", "1\n00:00:02,460 --> 00:00:03,820\nOne, two.\nThree.\n\n")]
    [InlineData(".vtt", "WEBVTT\n\n00:00:02.460 --> 00:00:03.820\nOne, two.\nThree.\n\n")]
    [InlineData(".ass", "[Script Info]\nScriptType: v4.00+\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:02.46,0:00:03.82,Default,,0,0,0,,{\\i1}One, two.{\\i0}\\NThree.\n")]
    public async Task ReadsExternalTextWithoutFormattingCommands(string extension, string contents)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "timed" + extension);
            await File.WriteAllTextAsync(path, contents);
            var cue = Assert.Single(await AlignmentServices.ReadCuesAsync(path, null));
            Assert.Equal(2460, cue.StartMs);
            Assert.Equal(3820, cue.EndMs);
            Assert.Equal("One, two.\nThree.", cue.Text);
        }
        finally { directory.Delete(true); }
    }
}
