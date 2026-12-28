using System.Runtime.InteropServices;

namespace Nuvio.Windows.Integration;

public enum TrayAction { Open = 1, Toggle, Back, Forward, Quit }

public interface ITrayIcon : IDisposable
{
    bool Installed { get; }
    bool CanHide();
    void Update(PlaybackActivity activity);
}

/// <summary>Attach to the existing window dispatcher. An unavailable notification area must never
/// leave the window hidden with no way to restore it.</summary>
public sealed class TrayIcon : ITrayIcon
{
    private const uint Add = 0, Modify = 1, Delete = 2;
    private const uint IconMessage = 0x8000 + 423, LeftUp = 0x202, RightUp = 0x205;
    private const nuint Id = 0x4E56;
    private readonly uint taskbarCreated;
    private readonly nint window;
    private readonly Procedure callback;
    private readonly Action<TrayAction> dispatch;
    private Notification icon;
    private bool hooked;
    private bool installed;
    private string tooltip = "";
    private PlaybackActivity current = PlaybackActivity.Idle;

    public TrayIcon(nint window, string image, Action<TrayAction> dispatch)
    {
        this.window = window;
        this.dispatch = dispatch;
        callback = WindowMessage;
        taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        var handle = LoadImageW(0, image, 1, 0, 0, 0x10 | 0x40); // IMAGE_ICON, LR_LOADFROMFILE | LR_DEFAULTSIZE
        if (handle == 0) return;
        icon = new Notification
        {
            Size = (uint)Marshal.SizeOf<Notification>(), Window = window, Id = (uint)Id, Message = IconMessage,
            Flags = 1 | 2 | 4, Icon = handle, Tip = "Nuvio"
        };
        hooked = SetWindowSubclass(window, callback, Id, 0);
        if (hooked) installed = Shell_NotifyIconW(Add, ref icon);
    }

    public bool Installed => installed;

    public void Update(PlaybackActivity activity)
    {
        current = activity;
        var next = "Nuvio · " + activity.TrayStatus;
        if (installed && tooltip != next)
        {
            icon.Tip = next;
            if (Shell_NotifyIconW(Modify, ref icon)) tooltip = next;
        }
    }

    public bool CanHide() => installed && Shell_NotifyIconW(Modify, ref icon);

    private nint WindowMessage(nint handle, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        try
        {
            if (message == taskbarCreated && taskbarCreated != 0)
            {
                installed = Shell_NotifyIconW(Add, ref icon) || Shell_NotifyIconW(Modify, ref icon);
                if (!installed) dispatch(TrayAction.Open);
            }
            if (message == IconMessage && wParam == Id)
            {
                if ((uint)lParam == LeftUp) dispatch(TrayAction.Open);
                else if ((uint)lParam == RightUp) Menu();
                return 0;
            }
        }
        catch (Exception) { /* No managed exception may cross the native subclass callback. */ }
        return DefSubclassProc(handle, message, wParam, lParam);
    }

    private void Menu()
    {
        if (!GetCursorPos(out var point)) return;
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            uint disabled = current.Ready ? 0u : 1u;
            AppendMenuW(menu, 0, (uint)TrayAction.Open, "Open Nuvio");
            AppendMenuW(menu, 1, 0, current.TrayStatus.Replace("&", "&&"));
            AppendMenuW(menu, disabled, (uint)TrayAction.Toggle, current.Playing ? "Pause" : "Play");
            uint seekDisabled = current.CanSeek ? 0u : 1u;
            AppendMenuW(menu, seekDisabled, (uint)TrayAction.Back, "Back 10 seconds");
            AppendMenuW(menu, seekDisabled, (uint)TrayAction.Forward, "Forward 10 seconds");
            AppendMenuW(menu, 0x800, 0, null);
            AppendMenuW(menu, 0, (uint)TrayAction.Quit, "Quit");
            SetForegroundWindow(window);
            var selection = TrackPopupMenu(menu, 0x100 | 0x2, point.X, point.Y, 0, window, 0);
            PostMessageW(window, 0, 0, 0);
            if (selection > 0) dispatch((TrayAction)selection);
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        if (installed) Shell_NotifyIconW(Delete, ref icon);
        if (hooked) RemoveWindowSubclass(window, callback, Id);
        if (icon.Icon != 0) DestroyIcon(icon.Icon);
        installed = hooked = false;
        icon.Icon = 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Notification
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    private delegate nint Procedure(nint handle, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("shell32.dll", ExactSpelling = true)] private static extern bool Shell_NotifyIconW(uint command, ref Notification data);
    [DllImport("comctl32.dll", ExactSpelling = true)] private static extern bool SetWindowSubclass(nint handle, Procedure callback, nuint id, nuint data);
    [DllImport("comctl32.dll", ExactSpelling = true)] private static extern bool RemoveWindowSubclass(nint handle, Procedure callback, nuint id);
    [DllImport("comctl32.dll", ExactSpelling = true)] private static extern nint DefSubclassProc(nint handle, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint LoadImageW(nint instance, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nuint item, string? label);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint exclude);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PostMessageW(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyMenu(nint menu);
}
