using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using global::Windows.Foundation;

namespace Nuvio.Desktop.Details;

// Keep each season pill or rating together when labels or text scale change.
public sealed class InlineWrapPanel : Panel
{
    private readonly List<(UIElement Child, Rect Bounds)> slots = [];

    public double Spacing { get; set; } = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        slots.Clear();
        var constraint = new Size(availableSize.Width, double.PositiveInfinity);
        double x = 0, y = 0, rowHeight = 0, used = 0;
        foreach (var child in Children)
        {
            // Measure collapsed ratings too so WinUI invalidates the panel when they appear.
            child.Measure(constraint);
            if (child.Visibility == Visibility.Collapsed) continue;
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > availableSize.Width)
            {
                x = 0;
                y += rowHeight + 8;
                rowHeight = 0;
            }
            slots.Add((child, new Rect(x, y, size.Width, size.Height)));
            used = Math.Max(used, x + size.Width);
            x += size.Width + Spacing;
            rowHeight = Math.Max(rowHeight, size.Height);
        }
        return new Size(used, y + rowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // At fractional display scales the arranged width can round down. Reuse the
        // measured rows so no item wraps into a row whose height was never reserved.
        foreach (var (child, bounds) in slots) child.Arrange(bounds);
        return finalSize;
    }
}
