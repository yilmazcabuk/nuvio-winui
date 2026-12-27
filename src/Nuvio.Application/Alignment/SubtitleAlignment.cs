using Nuvio.Domain.Alignment;

namespace Nuvio.Application.Alignment;

public sealed class AlignmentException(string message) : Exception(message);

public sealed record AlignmentSelection(string Source, int? AudioId, int? SubtitleId, string? ExternalSubtitle,
    int? ReferenceId, long PositionMs, long AudioDelayMs = 0)
{
    public override string ToString() => $"Subtitle {SubtitleId} at {PositionMs} ms";
}

public sealed record CueSample(IReadOnlyList<TimedCue> Selected, IReadOnlyList<IReadOnlyList<TimedCue>> References);
public sealed record AudioSample(long StartMs, float[] Samples);

public interface IAlignmentMedia
{
    Task<CueSample> CaptionsAsync(AlignmentSelection selection, bool includeReferences, CancellationToken ct);
    Task<AudioSample> AudioAsync(AlignmentSelection selection, CancellationToken ct);
    Task<string> SaveAsync(IReadOnlyList<TimedCue> cues, CancellationToken ct);
    void ReleaseFiles();
}

public interface ISpeechModel
{
    Task<bool> InstalledAsync(CancellationToken ct);
    Task InstallAsync(IProgress<int>? progress, CancellationToken ct);
    Task RemoveAsync(CancellationToken ct);
    Task<IReadOnlyList<long>> DetectStartsAsync(AudioSample sample, CancellationToken ct);
}

public enum MatchSource { Embedded, Speech }
public sealed record AlignmentProposal(AlignmentSelection Selection, MatchSource Source,
    TimingMatch Match, IReadOnlyList<TimedCue> Cues)
{
    internal int Revision { get; init; }
}

/// <summary>No playback mutation happens during analysis. The caller confirms a current result.</summary>
public sealed class SubtitleAlignment(IAlignmentMedia media, ISpeechModel model)
{
    private readonly Lock lifetime = new();
    private SpeechMonitor? monitor;
    private int version;
    public ISpeechModel Model { get; } = model;

    public async Task<AlignmentProposal?> AnalyzeAsync(AlignmentSelection selection, bool speechOnly = false,
        CancellationToken ct = default)
    {
        int request;
        lock (lifetime)
        {
            StopMonitoring();
            request = Interlocked.Increment(ref version);
        }
        Check(request, ct);
        if (selection.SubtitleId == null && selection.ExternalSubtitle == null)
            throw new AlignmentException("Select a text subtitle first.");
        var sample = await media.CaptionsAsync(selection, !speechOnly, ct).ConfigureAwait(false);
        Check(request, ct);
        var selected = DialogueMatcher.Starts(sample.Selected);
        if (selected.Length < 4)
            throw new AlignmentException("This subtitle has too few dialogue cues to align.");
        if (!speechOnly)
        {
            var best = await Task.Run(() => DialogueMatcher.ReliableFit(sample.References.Take(4)
                .Select(reference => DialogueMatcher.Match(selected, DialogueMatcher.Starts(reference), false, ct))
                .OfType<TimingMatch>(), selected[0], selected[^1]), ct).ConfigureAwait(false);
            Check(request, ct);
            if (best != null) return new(selection, MatchSource.Embedded, best, sample.Selected) { Revision = request };
            if (selection.ReferenceId != null) return null;
        }
        if (!await Model.InstalledAsync(ct).ConfigureAwait(false))
            throw new AlignmentException("No reliable reference found. Install the speech model or adjust the delay manually.");
        Check(request, ct);
        var result = await MatchSpeechAsync(selection, selected, ct).ConfigureAwait(false);
        Check(request, ct);
        return result == null ? null : new(selection, MatchSource.Speech, result, sample.Selected) { Revision = request };
    }

    private async Task<TimingMatch?> MatchSpeechAsync(AlignmentSelection selection, long[] selected, CancellationToken ct)
    {
        var audio = await media.AudioAsync(selection, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var speech = await Model.DetectStartsAsync(audio, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        long end = audio.StartMs + audio.Samples.Length / 16;
        var window = selected.Where(time => time >= audio.StartMs && time < end).ToArray();
        var playbackSpeech = selection.AudioDelayMs == 0 ? speech :
            speech.Select(time => time + selection.AudioDelayMs).ToArray();
        return DialogueMatcher.Match(window, playbackSpeech, true, ct);
    }

    public SpeechMonitor StartMonitoring(AlignmentSelection selection, long currentDelayMs)
    {
        lock (lifetime)
        {
            StopMonitoring();
            Interlocked.Increment(ref version);
            return monitor = new SpeechMonitor(selection, currentDelayMs, media, MatchSpeechAsync);
        }
    }

    private void StopMonitoring()
    {
        monitor?.Dispose();
        monitor = null;
    }

    public async Task<string> RetimeAsync(AlignmentProposal proposal, CancellationToken ct = default)
    {
        var request = proposal.Revision;
        Check(request, ct);
        var cues = await Task.Run(() => proposal.Match.Timeline.Retime(proposal.Cues, ct), ct).ConfigureAwait(false);
        Task<string> write;
        lock (lifetime)
        {
            Check(request, ct);
            if (cues.Count == 0) throw new AlignmentException("The correction would remove all captions.");
            // Register the write with the adapter before profile cleanup can run.
            write = media.SaveAsync(cues, ct);
        }
        var path = await write.ConfigureAwait(false);
        Check(request, ct);
        return path;
    }

    private void Check(int request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (request != Volatile.Read(ref version)) throw new OperationCanceledException();
    }

    public void ReleaseFiles()
    {
        lock (lifetime)
        {
            StopMonitoring();
            Interlocked.Increment(ref version);
            media.ReleaseFiles();
        }
    }
}
