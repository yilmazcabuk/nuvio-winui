using Nuvio.Domain.Alignment;

namespace Nuvio.Application.Alignment;

public enum SpeechEvent { None, Confirmed, Adjusted, Withdrawn, Unmatched, Failed, Stopped }
public readonly record struct SpeechUpdate(SpeechEvent Event, long? SetDelayMs = null);

/// <summary>One opt-in primary track. The host polls on its dispatcher every 250 ms and
/// applies any requested delay. Only a later observation of that delay confirms it.</summary>
public sealed class SpeechMonitor : IDisposable
{
    public const int IntervalMs = 250;
    private const int SamplePeriodMs = 120_000;
    private const int UnmatchedMs = 300_000;

    private sealed record Evidence(bool Failed, TimingMatch? Fit);
    private readonly AlignmentSelection original;
    private readonly long initialDelay;
    private readonly IAlignmentMedia media;
    private readonly Func<AlignmentSelection, long[], CancellationToken, Task<TimingMatch?>> analyze;
    private readonly CancellationTokenSource lifetime = new();
    private readonly CancellationToken cancellation;
    private int disposed;
    private Task<Evidence>? pending;
    private long[]? starts;
    private long applied;
    private long previousMs;
    private long sampledAt;
    private int nextSample;
    private int unmatchedTime;
    private bool confirmed;
    private bool reported;
    private int misses;
    private int awaitingTicks;
    private SpeechUpdate awaiting;

    internal SpeechMonitor(AlignmentSelection selection, long currentDelayMs, IAlignmentMedia media,
        Func<AlignmentSelection, long[], CancellationToken, Task<TimingMatch?>> analyze)
    {
        original = selection with { ReferenceId = null };
        initialDelay = applied = currentDelayMs;
        previousMs = selection.PositionMs;
        this.media = media;
        this.analyze = analyze;
        cancellation = lifetime.Token;
    }

    public SpeechUpdate Poll(AlignmentSelection current, long observedDelayMs, bool playing)
    {
        if (cancellation.IsCancellationRequested) return new(SpeechEvent.Stopped);
        if (current with { PositionMs = original.PositionMs, ReferenceId = null } != original)
            return End(SpeechEvent.Stopped);

        var advance = current.PositionMs - previousMs;
        previousMs = current.PositionMs;
        bool progressing = playing && advance is > 0 and <= 2000;
        if (awaiting.SetDelayMs is long target)
        {
            if (observedDelayMs == target) return Acknowledge(awaiting.Event, target);
            if (observedDelayMs != applied) return End(SpeechEvent.Stopped);
            if (++awaitingTicks >= 8) return End(SpeechEvent.Failed);
            return default;
        }
        // A manual adjustment or a new source takes precedence over every late sample.
        if (observedDelayMs != applied) return End(SpeechEvent.Stopped);
        if (!progressing) return default;
        if (nextSample > 0) nextSample -= IntervalMs;
        if (pending == null && nextSample <= 0)
        {
            sampledAt = current.PositionMs;
            pending = CollectAsync(current, cancellation);
            nextSample = SamplePeriodMs;
        }

        if (pending is { IsCompleted: true } sample)
        {
            pending = null;
            if (!sample.IsCompletedSuccessfully || sample.Result.Failed) return End(SpeechEvent.Failed);
            // Do not apply a pending answer to a different scene following a seek.
            if (Math.Abs(sampledAt - current.PositionMs) <= 60_000)
            {
                var fit = sample.Result.Fit;
                if (fit is { Confidence: >= .8 })
                {
                    misses = 0;
                    if (!fit.WithinTolerance(100, applied))
                        return Request(confirmed ? SpeechEvent.Adjusted : SpeechEvent.Confirmed, (long)fit.Timeline.ShiftMs);
                    if (!confirmed) return Acknowledge(SpeechEvent.Confirmed, applied);
                }
                else if (confirmed && ++misses >= 2)
                    return Request(SpeechEvent.Withdrawn, initialDelay);
            }
        }
        if (!confirmed && !reported && (unmatchedTime += IntervalMs) >= UnmatchedMs)
        {
            reported = true;
            return new(SpeechEvent.Unmatched);
        }
        return default;
    }

    private async Task<Evidence> CollectAsync(AlignmentSelection current, CancellationToken ct)
    {
        try
        {
            if (starts == null)
            {
                var captions = await media.CaptionsAsync(current, false, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                starts = DialogueMatcher.Starts(captions.Selected);
                if (starts.Length < 5) return new(true, null);
            }
            var fit = await analyze(current, starts, ct).ConfigureAwait(false);
            return new(false, fit);
        }
        catch (Exception error) when (error is OperationCanceledException or AlignmentException or IOException
            or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return new(true, null);
        }
    }

    private SpeechUpdate Request(SpeechEvent change, long delay)
    {
        if (delay == applied) return Acknowledge(change, delay);
        awaiting = new(change, delay);
        awaitingTicks = 0;
        return new(SpeechEvent.None, delay);
    }

    private SpeechUpdate Acknowledge(SpeechEvent change, long delay)
    {
        awaiting = default;
        applied = delay;
        confirmed = change != SpeechEvent.Withdrawn;
        unmatchedTime = misses = 0;
        reported = false;
        return new(change);
    }

    private SpeechUpdate End(SpeechEvent reason)
    {
        Dispose();
        return new(reason);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
