using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using global::Windows.Foundation;

namespace Nuvio.Desktop.Details;

// Keep each season pill or rating together when labels or text scale change.
public sealed class InlineWrapPanel : Panel
{
    public double Spacing { get; set; } = 8;

    protected override Size MeasureOverride(Size availableSize) => LayoutItems(availableSize.Width, false);

    protected override Size ArrangeOverride(Size finalSize)
    {
        LayoutItems(finalSize.Width, true);
        return finalSize;
    }

    private Size LayoutItems(double width, bool arrange)
    {
        double x = 0, y = 0, rowHeight = 0, used = 0;
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            if (!arrange) child.Measure(new Size(width, double.PositiveInfinity));
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > width)
            {
                x = 0;
                y += rowHeight + 8;
                rowHeight = 0;
            }
            if (arrange) child.Arrange(new Rect(x, y, size.Width, size.Height));
            used = Math.Max(used, x + size.Width);
            x += size.Width + Spacing;
            rowHeight = Math.Max(rowHeight, size.Height);
        }
        return new Size(used, y + rowHeight);
    }
}
