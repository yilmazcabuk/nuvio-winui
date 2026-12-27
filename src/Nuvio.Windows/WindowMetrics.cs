using System.Drawing;
using System.Runtime.InteropServices;

namespace Nuvio.Windows;

public static class WindowMetrics
{
    /// <summary>Physical coordinates. Keep a deliberate cross-display placement when its title bar remains usable.</summary>
    public static Rectangle RestoreBounds(Rectangle bounds, Rectangle work, double density, bool multipleDisplays)
    {
        if (work.Width <= 0 || work.Height <= 0 || bounds.Width <= 0 || bounds.Height <= 0) return bounds;

        // The caption buttons occupy the rightmost part of the title bar. A sliver containing
        // only those buttons does not give a mouse user a way to drag the window back.
        var drag = Math.Min(bounds.Width, (int)Math.Ceiling(64 * density));
        var title = Math.Min(bounds.Height, (int)Math.Ceiling(48 * density));
        var buttons = Math.Min(bounds.Width - drag, (int)Math.Ceiling(3 * 46 * density));
        var visibleDrag = Math.Min(bounds.Right - buttons, work.Right) - Math.Max(bounds.Left, work.Left);
        var oversized = bounds.Width > work.Width || bounds.Height > work.Height;
        if (visibleDrag >= drag && bounds.Top >= work.Top && bounds.Top + title <= work.Bottom &&
            (!oversized || multipleDisplays)) return bounds;

        var width = Math.Min(bounds.Width, work.Width);
        var height = Math.Min(bounds.Height, work.Height);
        return new Rectangle(work.Left + (work.Width - width) / 2, work.Top + (work.Height - height) / 2,
            width, height);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint handle);

    public static double Density(nint handle) => GetDpiForWindow(handle) is > 0 and var dpi ? dpi / 96d : 1d;
}
