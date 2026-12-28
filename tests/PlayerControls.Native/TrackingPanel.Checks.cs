using Nuvio.Domain.Tracking;

namespace Nuvio.Desktop.Tracking;

public sealed partial class TrackingPanel
{
    internal static void CheckSelection(List<string> results)
    {
        var first = new TrackingList("one", "One", false, []);
        var second = new TrackingList("two", "Two", false, []);
        if (ListIndex([first, second], 1, [second, first]) != 0 ||
            ListIndex([first, second], 2, [first]) != 1 ||
            ListIndex([first], 2, [second, first]) != 3)
            throw new InvalidOperationException("Tracking lost its list on refresh.");
        var episode = new TrackingTitle("tt123", "Show", true, 2, 1);
        var next = episode with { Episode = 2 };
        if (TitleIndex([next, episode], episode, 0) != 1 || TitleIndex([episode], next, 1) != 0 ||
            TitleIndex([episode, next], episode with { Season = 1 }, 1) != 1 || TitleIndex([], next, 1) != -1)
            throw new InvalidOperationException("Tracking lost the selected episode on refresh.");
        results.Add("Tracking preserves list IDs, progress and watched sections, episodes and nearest neighbors");
    }
}
