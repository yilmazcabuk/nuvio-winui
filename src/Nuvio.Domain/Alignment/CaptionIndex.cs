using System.Text;

namespace Nuvio.Domain.Alignment;

/// <summary>Find every active cue even after a seek or the end of a shorter overlapping sign.</summary>
public sealed class CaptionIndex
{
    private readonly TimedCue[] cues;
    private readonly long[] lastEnd;

    public CaptionIndex(IEnumerable<TimedCue> source)
    {
        cues = source.OrderBy(cue => cue.StartMs).ToArray();
        lastEnd = new long[cues.Length];
        long end = 0;
        for (int i = 0; i < cues.Length; i++)
            lastEnd[i] = end = Math.Max(end, cues[i].EndMs);
    }

    public string TextAt(long ms)
    {
        // The prefix maximum is monotonic even for nested or equal-start intervals.
        int low = 0, high = cues.Length;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (lastEnd[mid] <= ms) low = mid + 1;
            else high = mid;
        }
        if (low == cues.Length || cues[low].StartMs > ms) return "";
        var first = cues[low].Text;
        StringBuilder? lines = null;
        for (int i = low + 1; i < cues.Length && cues[i].StartMs <= ms; i++)
        {
            if (cues[i].EndMs <= ms) continue;
            (lines ??= new StringBuilder(first)).Append('\n').Append(cues[i].Text);
        }
        return lines?.ToString() ?? first;
    }
}
