namespace Nuvio.Domain.Alignment;

public sealed record TimedCue(long StartMs, long EndMs, string Text)
{
    public bool IsDialogue
    {
        get
        {
            var text = Text.AsSpan().Trim();
            if (text.IsEmpty || EndMs <= StartMs || StartMs < 0 ||
                text[0] is '♫' or '♪' || text.Contains(@"{\p1", StringComparison.OrdinalIgnoreCase)) return false;
            return !(text[0] == '[' && text[^1] == ']' || text[0] == '(' && text[^1] == ')');
        }
    }

    public override string ToString() => $"{StartMs}–{EndMs} ms";
}

/// <summary>Maps subtitle timestamps to playback time. Positive delay displays captions later.</summary>
public readonly record struct SubtitleTimeline(double Rate, double ShiftMs)
{
    public static SubtitleTimeline Delay(long milliseconds) => new(1, milliseconds);

    public static long Adjust(long currentMs, int stepMs) =>
        stepMs == 0 ? 0 : Math.Clamp(currentMs + stepMs, -60_000, 60_000);

    public long Map(long milliseconds) => checked((long)Math.Round(milliseconds * Rate + ShiftMs));
    public long CorrectionAt(long milliseconds) => Map(milliseconds) - milliseconds;

    public IReadOnlyList<TimedCue> Retime(IReadOnlyList<TimedCue> cues, CancellationToken ct = default)
    {
        if (Rate is < 0.9 or > 1.1 || !double.IsFinite(Rate) || !double.IsFinite(ShiftMs))
            throw new ArgumentOutOfRangeException(nameof(Rate));
        var result = new List<TimedCue>(cues.Count);
        foreach (var cue in cues)
        {
            ct.ThrowIfCancellationRequested();
            var start = Math.Max(0, Map(cue.StartMs));
            var end = Map(cue.EndMs);
            // Keep formatting, signs and SDH events even though they do not determine the fit.
            if (end > start) result.Add(cue with { StartMs = start, EndMs = end });
        }
        return result;
    }
}

public sealed record TimingMatch(SubtitleTimeline Timeline, double Confidence, int Matches)
{
    public bool WithinTolerance(int toleranceMs, long currentDelayMs = 0) =>
        Timeline.Rate == 1 && Math.Abs(Timeline.ShiftMs - currentDelayMs) <= toleranceMs;
}
