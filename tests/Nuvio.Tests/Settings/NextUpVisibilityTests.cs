using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

namespace Nuvio.Tests.Settings;

public sealed class NextUpVisibilityTests
{
    private static readonly NextUpKey First = new("test", 1, 2);
    private static readonly NextUpKey Second = new("other", 1, 2);

    [Fact]
    public void HidingOnlyAffectsTheCurrentCompletion()
    {
        var local = NextUpVisibility.Empty.Edit(First, true, false);
        Assert.Empty(local.Pending);
        Assert.Contains(First, local.Hidden);
        Assert.DoesNotContain(First with { Number = 3 }, local.Hidden);
        Assert.Empty(local.Edit(First, false, false).Hidden);
    }

    [Fact]
    public void ConcurrentRestoreSurvivesTheAckOfAnEarlierHide()
    {
        var sent = NextUpVisibility.Empty.Edit(First, true, true);
        var merged = sent.Merge([Second]);
        var newer = sent.Edit(First, false, true).Acknowledge(sent, merged);
        Assert.Equal([Second], newer.Hidden);
        Assert.Equal([First], newer.Pending);
        var accepted = newer.Merge(merged);
        Assert.Equal([Second], accepted);
        Assert.Empty(newer.Acknowledge(newer, accepted).Pending);
    }

    [Fact]
    public void BatchRestoreClearsOnlyTheEditedSeriesAndPreservesPendingUnhides()
    {
        var sibling = First with { Number = 4 };
        var hidden = new NextUpVisibility([First, sibling, Second], [First]);
        var restored = hidden.RestoreSeries([First.ContentId, First.ContentId], true);
        Assert.Equal([Second], restored.Hidden);
        Assert.Equal([First, sibling], restored.Pending);
        Assert.Equal([Second], restored.Merge(hidden.Hidden));
        Assert.Same(restored, restored.RestoreSeries([First.ContentId], true));
        Assert.Empty(hidden.RestoreSeries([First.ContentId], false).Pending);
    }

    [Fact]
    public void InvalidOrDuplicateKeysCannotBePublished()
    {
        Assert.False(NextUpVisibility.Valid(null));
        Assert.False(NextUpVisibility.Valid([First, First]));
        Assert.False(NextUpVisibility.Valid([new("C:\\file", 1, 1)]));
        Assert.False(NextUpVisibility.Valid([new("https://test.invalid", 1, 1)]));
        Assert.False(NextUpVisibility.Valid([new("test", 0, 1)]));
    }
}
