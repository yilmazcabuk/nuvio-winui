using Nuvio.Domain.Alignment;

namespace Nuvio.Tests.Alignment;

public sealed class CaptionIndexTests
{
    [Fact]
    public void OverlappingCaptionsUseExclusiveEndsAndReturnToEarlierDialogueAfterSeeking()
    {
        var index = new CaptionIndex([
            new(2000, 3000, "Sign"),
            new(1000, 6000, "Dialogue"),
            new(2000, 4500, "Other voice"),
            new(6000, 6500, "Next")]);
        Assert.Equal("", index.TextAt(999));
        Assert.Equal("Dialogue\nSign\nOther voice", index.TextAt(2000));
        Assert.Equal("Dialogue\nOther voice", index.TextAt(3000));
        Assert.Equal("Dialogue", index.TextAt(5000));
        Assert.Equal("Next", index.TextAt(6000));
        Assert.Equal("", index.TextAt(6500));
        Assert.Equal("Dialogue", index.TextAt(1000));
        Assert.Equal("", new CaptionIndex([]).TextAt(5000));
    }
}
