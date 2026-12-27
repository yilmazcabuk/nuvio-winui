using System.Diagnostics;
using System.Runtime.CompilerServices;
using FlyleafLib.MediaPlayer;
using Nuvio.Media.Player;
using Vortice.DXGI;

namespace Nuvio.Tests.PlaybackProbe;

/// <summary>Record the selected process's swap chain. All statistics and formatting run after sampling.</summary>
internal sealed class DxgiTrace
{
    private readonly List<FrameStatistics> samples = [];

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "engine")]
    internal static extern ref Player Engine(FlyleafPlayer player);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "framesFailed")]
    internal static extern ref uint Missed(Player player);

    public bool Record(FrameStatistics sample)
    {
        if (sample.PresentCount == 0 || samples.Count > 0 && samples[^1].PresentCount == sample.PresentCount)
            return false;
        samples.Add(sample);
        return true;
    }

    public IEnumerable<string> Describe()
    {
        var intervals = new List<double>();
        var refreshes = new List<uint>();
        int batches = 0, invalid = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            var before = samples[i - 1];
            var after = samples[i];
            // QPC is a scheduler sample. Use it only when it belongs to the refresh of this presentation.
            if (after.PresentCount <= before.PresentCount || before.SyncQPCTime <= 0 ||
                after.SyncQPCTime <= before.SyncQPCTime || after.PresentRefreshCount <= before.PresentRefreshCount ||
                before.PresentRefreshCount != before.SyncRefreshCount || after.PresentRefreshCount != after.SyncRefreshCount)
                invalid++;
            else if (after.PresentCount - before.PresentCount != 1) batches++;
            else
            {
                refreshes.Add(after.PresentRefreshCount - before.PresentRefreshCount);
                intervals.Add(Stopwatch.GetElapsedTime(before.SyncQPCTime, after.SyncQPCTime).TotalMilliseconds);
            }
        }
        yield return $"DXGI observations={samples.Count} adjacent={intervals.Count} batches={batches} invalid={invalid}";
        if (samples.Count > 0)
            yield return $"PresentCount first={samples[0].PresentCount} last={samples[^1].PresentCount}";
        if (intervals.Count == 0)
        {
            yield return "Adjacent DXGI timing unavailable.";
            yield break;
        }

        intervals.Sort();
        var median = (intervals[(intervals.Count - 1) / 2] + intervals[intervals.Count / 2]) / 2;
        var p95 = intervals[(int)Math.Ceiling(intervals.Count * .95) - 1];
        yield return FormattableString.Invariant($"Adjacent DXGI sync median={median:F2}ms p95={p95:F2}ms max={intervals[^1]:F2}ms");
        yield return "Refresh interval histogram " + string.Join(", ",
            refreshes.GroupBy(r => r).OrderBy(g => g.Key).Select(g => $"{g.Key}x{g.Count()}"));
    }
}
