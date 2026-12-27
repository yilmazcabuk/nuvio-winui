namespace Nuvio.Domain.Alignment;

/// <summary>Compare dialogue onsets, independent of subtitle language. A repeated timing
/// pattern without a clear winner must never cause an automatic correction.</summary>
public static class DialogueMatcher
{
    private const int MaxShift = 60_000;
    private const int Bin = 50;
    private const int Zero = MaxShift / Bin;
    private static readonly double[] Rates = [1, 1.001, 1 / 1.001, 24d / 25, 25d / 24, 23.976 / 25, 25 / 23.976];

    public static long[] Starts(IEnumerable<TimedCue> cues)
    {
        var starts = cues.Where(cue => cue.IsDialogue).Select(c => c.StartMs).Order();
        var result = new List<long>();
        foreach (var start in starts)
            if (result.Count == 0 || start - result[^1] >= 350) result.Add(start);
        return result.ToArray();
    }

    public static TimingMatch? Match(IReadOnlyList<long> subtitle, IReadOnlyList<long> reference,
        bool speech, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var min = speech ? 5 : 4;
        if (subtitle.Count < min || reference.Count < min) return null;
        // Inputs are ordered. Subsample long features evenly, preserving both endpoints.
        int count = Math.Min(subtitle.Count, 1200);
        var target = new long[count];
        for (int i = 0; i < count; i++) target[i] = subtitle[i * (subtitle.Count - 1) / (count - 1)];
        if (target[^1] - target[0] < 6000) return null;
        int tolerance = speech ? 320 : 200;
        var fits = new List<TimingMatch>();
        var bins = new int[2 * Zero + 1];
        foreach (var rate in Rates)
        {
            // A short audio sample cannot establish whole-film drift.
            if ((speech || target[^1] - target[0] < 90_000) && rate != 1) break;
            Array.Clear(bins);
            int first = 0;
            foreach (var time in target)
            {
                ct.ThrowIfCancellationRequested();
                double point = time * rate;
                while (first < reference.Count && reference[first] < point - MaxShift) first++;
                for (int j = first; j < reference.Count && reference[j] <= point + MaxShift; j++)
                    bins[Zero + (int)Math.Round((reference[j] - point) / Bin)]++;
            }
            // Score distinct peaks, including nearby votes jittered across adjacent bins.
            for (var attempt = 0; attempt < 8; attempt++)
            {
                int best = 0, weight = 0;
                for (int i = 0; i < bins.Length; i++)
                {
                    var strength = bins[i] * 2 + (i > 0 ? bins[i - 1] : 0) +
                        (i < bins.Length - 1 ? bins[i + 1] : 0);
                    if (strength > weight) { weight = strength; best = i; }
                }
                if (weight < 2) break;
                var left = Math.Max(0, best - 10);
                Array.Clear(bins, left, Math.Min(bins.Length, best + 11) - left);
                var candidate = Score(target, reference, rate, (best - Zero) * Bin, tolerance, min);
                if (candidate != null) fits.Add(candidate);
            }
        }
        ct.ThrowIfCancellationRequested();
        var winner = ReliableFit(fits, target[0], target[^1]);
        return winner?.Confidence >= (speech ? .62 : .72) ? winner : null;
    }

    public static TimingMatch? ReliableFit(IEnumerable<TimingMatch> candidates, long start, long end)
    {
        var fits = candidates.ToArray();
        var winner = fits.MaxBy(match => match.Confidence);
        if (winner == null) return null;
        // Very similar transforms can describe the same local delay. Penalize only another
        // plausible timeline that would visibly shift a different section of this subtitle.
        var bestFit = winner.Timeline;
        foreach (var fit in fits)
        {
            if (winner.Confidence - fit.Confidence >= .075) continue;
            if (Math.Abs(fit.Timeline.Map(start) - bestFit.Map(start)) > 500 ||
                Math.Abs(fit.Timeline.Map(end) - bestFit.Map(end)) > 500) return null;
        }
        return winner;
    }

    private static TimingMatch? Score(long[] target, IReadOnlyList<long> reference, double rate,
        double offset, int tolerance, int minimum)
    {
        var deltas = new double[target.Length];
        int matched = 0, cursor = 0;
        long first = -1, last = -1;
        foreach (var time in target)
        {
            if (cursor == reference.Count) break;
            var expected = time * rate + offset;
            while (cursor + 1 < reference.Count && Math.Abs(reference[cursor + 1] - expected) <
                Math.Abs(reference[cursor] - expected)) cursor++;
            if (Math.Abs(reference[cursor] - expected) > tolerance) continue;
            if (first < 0) first = time;
            last = time;
            deltas[matched++] = reference[cursor++] - time * rate;
        }
        if (matched < minimum || last - first < (target[^1] - target[0]) / 2) return null;
        Array.Sort(deltas, 0, matched);
        var shift = Math.Round(deltas[matched / 2]);
        double score = 0;
        for (int i = 0; i < matched; i++)
            score += Math.Max(0, 1 - Math.Abs(deltas[i] - shift) / (tolerance * 1.5));
        return new(new(rate, shift), score / target.Length, matched);
    }
}
