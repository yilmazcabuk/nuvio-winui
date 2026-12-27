using Nuvio.Domain.Streams;

namespace Nuvio.Tests.Streams;

public sealed class StreamPlanTests
{
    [Fact]
    public void AutomaticSkipsDuplicatesAndStopsAfterPlaybackStarts()
    {
        var low = new StreamOption("720p", "", "a");
        var high = new StreamOption("1080p", "", "b");
        var best = new StreamOption("Movie", "4K", "c");
        var auto = StreamPlan.Automatic([low, best, high, best, new("HDCAM", "4K", "d")]);
        Assert.Same(best, auto.Current);
        Assert.True(auto.AdvanceAfterFailure());
        Assert.Same(high, auto.Current);
        auto.Started();
        Assert.False(auto.AdvanceAfterFailure());
        var manual = StreamPlan.Manual(low);
        Assert.Same(low, manual.Current);
        Assert.False(manual.AdvanceAfterFailure());
    }

    [Fact]
    public void TiesPreserveProviderOrderAndExhaustionDoesNotLoop()
    {
        var plan = StreamPlan.Automatic([new("First", "", "a"), new("Second", "", "b")]);
        Assert.Equal("First", plan.Current.Name);
        Assert.True(plan.AdvanceAfterFailure());
        Assert.Equal("Second", plan.Current.Name);
        Assert.False(plan.AdvanceAfterFailure());
    }
}
