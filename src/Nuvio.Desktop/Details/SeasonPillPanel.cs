using Microsoft.UI.Xaml.Controls;
using global::Windows.Foundation;

namespace Nuvio.Desktop.Details;

// Season labels vary by language, digit count and text scale. Keep each pill
// at its natural width and move it to the next line as a unit.
public sealed class SeasonPillPanel : Panel
{
    protected override Size MeasureOverride(Size availableSize) => LayoutPills(availableSize.Width, false);

    protected override Size ArrangeOverride(Size finalSize)
    {
        LayoutPills(finalSize.Width, true);
        return finalSize;
    }

    private Size LayoutPills(double width, bool arrange)
    {
        const double gap = 8;
        double x = 0, y = 0, rowHeight = 0, used = 0;
        foreach (var child in Children)
        {
            if (!arrange) child.Measure(new Size(width, double.PositiveInfinity));
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > width)
            {
                x = 0;
                y += rowHeight + gap;
                rowHeight = 0;
            }
            if (arrange) child.Arrange(new Rect(x, y, size.Width, size.Height));
            used = Math.Max(used, x + size.Width);
            x += size.Width + gap;
            rowHeight = Math.Max(rowHeight, size.Height);
        }
        return new Size(used, y + rowHeight);
    }
}
