using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Installed checks use the registered classes on a disposable VM. The extracted image
// takes a separate, guarded path that never sends an actual URI to Windows Shell.
internal static class Activation
{
    public static void Verify(string installRoot, IsolatedActivation? probe = null)
    {
        foreach (var first in new[] { "nuvio", "Nuvio.Stremio" })
        {
            using var primary = Launch(first, probe);
            using var owner = probe?.Owner() ?? Process.GetProcessById(GetProcessId(primary));
            nint handle = 0;
            Wait(() => !owner.HasExited && (handle = ClientWindow(owner.Id)) != 0 && !IsHungAppWindow(handle),
                "Cold protocol launch");
            try
            {
                CheckRuntime(owner, installRoot);

                probe?.CheckOwner(handle);
                using (var warm = Launch(first, probe)) CheckExit(warm);
                if (owner.HasExited || IsHungAppWindow(handle)) throw new InvalidOperationException("Warm activation failed.");
                if (probe != null) ScreenPlacement.MoveBeyondMonitors(handle);
                ShowWindowAsync(handle, 6); // SW_MINIMIZE
                Wait(() => IsIconic(handle), "Minimize");
                using var secondary = Launch(first == "nuvio" ? "Nuvio.Stremio" : "nuvio", probe);
                CheckExit(secondary);
                Wait(() => !owner.HasExited && !IsIconic(handle) && !IsHungAppWindow(handle) &&
                    ClientWindow(owner.Id) == handle, "Restore after second link");
                if (probe != null) ScreenPlacement.VerifyCaption(handle);
                if (!RequestClose(handle) || !owner.WaitForExit(15_000))
                    throw new InvalidOperationException("Desktop shutdown failed.");
                // GetProcessById tracks lifetime only. Read exit status through the original shell handle.
                CheckExit(primary);
                probe?.CheckShutdown();
                Console.WriteLine($"Verified {first} cold and warm launches, bundled runtimes, minimized restore and exit.");
            }
            finally
            {
                if (!owner.HasExited && ClientWindow(owner.Id) == handle)
                {
                    Console.WriteLine($"Incomplete activation. Main window minimized {IsIconic(handle)}.");
                    RequestClose(handle);
                    owner.WaitForExit(5_000);
                }
            }
        }
    }

    internal static void CheckRuntime(Process app, string installRoot, params string[] extra)
    {
        app.Refresh();
        var modules = app.Modules.OfType<ProcessModule>().ToArray();
        string[] required = ["Nuvio.Desktop.exe", "coreclr.dll", "Microsoft.UI.Xaml.dll", .. extra];
        foreach (var file in required)
            if (!modules.Any(module => module.FileName.Equals(Path.Combine(installRoot, file),
                StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"Missing installed module {file}.");
        if (modules.Any(module => module.ModuleName.ToLowerInvariant() is "jvm.dll" or "nuvio_core.dll" ||
            module.ModuleName.StartsWith("libmpv", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Found a retired runtime.");
    }

    internal static bool RequestClose(nint handle) => PostMessageW(handle, 0x0010, 0, 0);

    // Process.MainWindowHandle can select a transient WinUI helper instead of the client frame.
    internal static nint ClientWindow(int pid)
    {
        nint handle = 0;
        while ((handle = FindWindowExW(0, handle, null, "Nuvio")) != 0)
        {
            GetWindowThreadProcessId(handle, out int actual);
            if (actual == pid && IsWindowVisible(handle)) return handle;
        }
        return 0;
    }

    private static void CheckExit(SafeProcessHandle child)
    {
        if (WaitForSingleObject(child, 15_000) != 0 || !GetExitCodeProcess(child, out var code) || code != 0)
            throw new InvalidOperationException("Activation did not exit cleanly.");
    }

    private static void Wait(Func<bool> completed, string step)
    {
        var started = Stopwatch.StartNew();
        while (!completed())
        {
            if (started.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException(step);
            Thread.Sleep(100);
        }
    }

    private static SafeProcessHandle Launch(string handler, IsolatedActivation? probe)
    {
        if (probe != null) return probe.Open(handler);
        return Shell(handler, 0, Link(handler));
    }

    internal static string Link(string handler) => handler switch
    {
        "nuvio" => "nuvio://downloads",
        "Nuvio.Stremio" => "stremio://127.0.0.1:1/manifest.json",
        _ => throw new ArgumentException("Unknown test handler.")
    };

    internal static SafeProcessHandle Shell(string? handler, nint key, string file)
    {
        var info = new ShellInfo
        {
            Size = Marshal.SizeOf<ShellInfo>(),
            Mask = (key == 0 ? 1 : 3) | 0x40 | 0x100 | 0x400 | 0x8000, // CLASSNAME or CLASSKEY, process, sync, no UI/console
            Verb = "open", Class = handler, ClassKey = key, Show = 1, File = file
        };
        if (!ShellExecuteExW(ref info)) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (info.Process == 0) throw new InvalidOperationException("Missing shell process handle.");
        return new SafeProcessHandle(info.Process, ownsHandle: true);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellInfo
    {
        public int Size, Mask;
        public nint Window;
        public string Verb, File;
        public nint Parameters, Directory;
        public int Show;
        public nint Instance, IdList;
        public string? Class;
        public nint ClassKey;
        public uint HotKey;
        public nint Icon, Process;
    }

    [DllImport("shell32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool ShellExecuteExW(ref ShellInfo info);
    [DllImport("kernel32.dll")] private static extern int GetProcessId(SafeProcessHandle process);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(SafeProcessHandle process, uint timeout);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint handle, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint handle);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint handle);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint handle);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint handle, out int id);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PostMessageW(nint handle, int message, nint w, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowExW(nint parent, nint after, string? type, string title);
}
