using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Only for the empty, disconnected interactive VM after verifying the installer-owned commands.
internal static class Activation
{
    public static void Verify(string installRoot)
    {
        // Target the registered classes explicitly so the test never changes the user's default apps.
        foreach (var first in new[] { "nuvio", "Nuvio.Stremio" })
        {
            using var primary = Launch(first);
            using var owner = Process.GetProcessById(GetProcessId(primary));
            Wait(() =>
            {
                owner.Refresh();
                return !owner.HasExited && owner.MainWindowHandle != 0 && owner.Responding;
            }, "Cold protocol launch");
            var handle = owner.MainWindowHandle;
            var modules = owner.Modules.OfType<ProcessModule>().ToArray();
            foreach (var file in new[] { "Nuvio.Desktop.exe", "coreclr.dll", "Microsoft.UI.Xaml.dll" })
                if (!modules.Any(module => module.FileName.Equals(Path.Combine(installRoot, file),
                    StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException($"Missing installed module {file}.");
            if (modules.Any(module => module.ModuleName.ToLowerInvariant() is "jvm.dll" or "nuvio_core.dll"))
                throw new InvalidDataException("Found a retired runtime.");

            ShowWindowAsync(handle, 6); // SW_MINIMIZE
            Wait(() => IsIconic(handle), "Minimize");
            using var secondary = Launch(first == "nuvio" ? "Nuvio.Stremio" : "nuvio");
            if (WaitForSingleObject(secondary, 15_000) != 0 || !GetExitCodeProcess(secondary, out var code) || code != 0)
                throw new InvalidOperationException("Protocol activation did not forward to the first process.");
            Wait(() => !owner.HasExited && owner.Responding && !IsIconic(handle), "Restore after second link");
            if (!owner.CloseMainWindow() || !owner.WaitForExit(15_000) || owner.ExitCode != 0)
                throw new InvalidOperationException("Desktop shutdown failed.");
            Console.WriteLine($"Verified offline launch via {first}, bundled runtimes, foreground restoration and exit.");
        }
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

    private static SafeProcessHandle Launch(string handler)
    {
        var info = new ShellInfo
        {
            Size = Marshal.SizeOf<ShellInfo>(),
            Mask = 0x00000001 | 0x00000040 | 0x00000100 | 0x00000400, // CLASSNAME, NOCLOSEPROCESS, NOASYNC, FLAG_NO_UI
            Verb = "open", Class = handler, Show = 1,
            File = handler == "nuvio" ? "nuvio://downloads" : "stremio://example.invalid/manifest.json"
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
        public string Class;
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
}
