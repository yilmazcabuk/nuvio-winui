using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Nuvio.Windows.Integration;

namespace Nuvio.Desktop;

// Explicit shell probe. Use a temporary icon with a hidden, real top-level window.
// No Explorer preferences, shortcuts, associations or user profiles are changed.
internal static class WindowsShellChecks
{
    public static void Run(Window window, List<string> results)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        var playing = new PlaybackActivity(true, true, "Local video", null, 5, 120);
        var commands = new List<TrayAction>();
        using (var icon = new TrayIcon(hwnd, new WindowsPreferences().IconPath(AppContext.BaseDirectory), commands.Add))
        {
            icon.Update(playing);
            Require(icon.Installed && icon.CanHide(), "Explorer accepts the playback icon before hide");
            LeftClick();
            Require(commands is [TrayAction.Open], "Left click routes to Open");
            icon.Update(playing with { Playing = false });
            Require(icon.CanHide(), "Explorer accepts the paused tooltip");
        }
        LeftClick();
        Require(commands.Count == 1, "Disposed icon ignores late activation");

        const uint continuous = 0x80000000;
        uint before = SetThreadExecutionState(continuous);
        try
        {
            using var wake = new DisplayWake();
            wake.Update(playing);
            Require(SetThreadExecutionState(continuous | 3) == (continuous | 3), "Playback holds display and system wake");
            wake.Update(PlaybackActivity.Idle);
            Require(SetThreadExecutionState(continuous) == continuous, "Idle releases display and system wake");
            wake.Update(playing);
        }
        finally
        {
            var disposed = SetThreadExecutionState(before);
            Require(before != 0 && disposed == continuous, "Disposal clears active playback wake");
        }

        void LeftClick() => SendMessageW(hwnd, 0x8000 + 423, 0x4E56, 0x202);
        void Require(bool passed, string name)
        {
            if (!passed) throw new InvalidOperationException(name);
            results.Add(name);
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint SetThreadExecutionState(uint flags);
}
