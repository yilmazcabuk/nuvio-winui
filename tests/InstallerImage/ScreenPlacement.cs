using System.Runtime.InteropServices;

internal static class ScreenPlacement
{
    // Restrict movement to the probe's own window on the private desktop.
    public static void MoveBeyondMonitors(nint window)
    {
        const int virtualLeft = 76, virtualTop = 77, virtualWidth = 78;
        var x = GetSystemMetrics(virtualLeft) + GetSystemMetrics(virtualWidth) + 256;
        var y = GetSystemMetrics(virtualTop) + 48;
        if (!SetWindowPos(window, 0, x, y, 0, 0, 1 | 4 | 16) || // no resize, z-order change or activation
            !GetWindowRect(window, out var rect) || MonitorFromRect(ref rect, 0) != 0)
            throw new InvalidOperationException("Could not position the test window entirely outside all monitors.");
        Console.WriteLine($"Before minimize the frame at ({rect.Left}, {rect.Top}) intersected no monitor.");
    }

    public static void VerifyCaption(nint window)
    {
        // Check a sizable piece of the title bar, not just a one-pixel intersection with the window.
        Bounds rect = default;
        if (!SpinWait.SpinUntil(() =>
        {
            if (!GetWindowRect(window, out rect)) return false;
            var caption = new Bounds(rect.Left + 16, rect.Top + 12, rect.Left + 144, rect.Top + 36);
            var monitor = MonitorFromRect(ref caption, 0);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            return monitor != 0 && GetMonitorInfoW(monitor, ref info) &&
                caption.Left >= info.Work.Left && caption.Right <= info.Work.Right &&
                caption.Top >= info.Work.Top && caption.Bottom <= info.Work.Bottom;
        }, 5_000))
            throw new InvalidOperationException($"Restored caption still inaccessible at ({rect.Left}, {rect.Top}).");
        Console.WriteLine($"Restored frame at ({rect.Left}, {rect.Top}) has a reachable title bar.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private record struct Bounds(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Bounds Screen, Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Bounds rect);
    [DllImport("user32.dll")] private static extern nint MonitorFromRect(ref Bounds rect, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
}
