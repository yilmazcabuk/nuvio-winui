using System.Runtime.InteropServices;

namespace Nuvio.Windows;

public static class WindowMetrics
{
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint handle);

    public static double Density(nint handle) => GetDpiForWindow(handle) is > 0 and var dpi ? dpi / 96d : 1d;
}
