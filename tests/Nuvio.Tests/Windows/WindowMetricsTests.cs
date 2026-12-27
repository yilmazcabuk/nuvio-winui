using System.Drawing;
using Nuvio.Windows;

namespace Nuvio.Tests.Windows;

public sealed class WindowMetricsTests
{
    private static readonly Rectangle Work = new(-1920, 40, 1920, 1040);

    [Theory]
    [InlineData(-3400, 120)] // Disconnected monitor on the left
    [InlineData(220, 120)]   // Disconnected monitor on the right
    [InlineData(-2900, 80)]  // Only the caption buttons remain at 150%
    [InlineData(-800, 1020)] // Less than a 48 DIP title bar remains
    [InlineData(-800, 20)]   // Taskbar now at the top
    public void RecenterRestoresADraggableTitleBar(int x, int y)
    {
        var moved = WindowMetrics.RestoreBounds(new(x, y, 1200, 800), Work, 1.5, false);
        Assert.Equal(new Rectangle(-1560, 160, 1200, 800), moved);
    }

    [Fact]
    public void PartialVisibilityUsesTheCurrentDpiOnlyOnce()
    {
        var original = new Rectangle(-112, 40, 900, 600);
        Assert.Equal(original, WindowMetrics.RestoreBounds(original, Work, 1.5, false));
        Assert.Equal(new Rectangle(-1410, 260, 900, 600), WindowMetrics.RestoreBounds(original, Work, 2, false));
    }

    [Fact]
    public void ShrinkOversizedWindowOnlyWhenTheSecondDisplayIsGone()
    {
        var across = new Rectangle(-1600, 40, 2560, 1440);
        Assert.Equal(across, WindowMetrics.RestoreBounds(across, Work, 1.5, true));
        Assert.Equal(Work, WindowMetrics.RestoreBounds(across, Work, 1.5, false));
        Assert.Equal(across, WindowMetrics.RestoreBounds(across, Rectangle.Empty, 1.5, false));
    }
}
