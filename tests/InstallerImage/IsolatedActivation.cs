using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Nuvio.Windows.Integration;
using Nuvio.Windows.Updates;
using static System.Environment;

internal enum ProbeMode { Activation, Recovery, Tray }

// ShellExecuteEx can delegate URL activation to Explorer. Give it only a local test
// document. The guarded verb checks the sandbox before creating a client process.
internal sealed class IsolatedActivation
{
    private const string Prefix = "NuvioActivation-";
    private const string Profile = "NUVIO_TEST_PROFILE";
    private const string Image = "NUVIO_PROBE_IMAGE";
    private static string Self => ProcessPath ?? throw new InvalidOperationException("Missing test host");
    private readonly string id;
    private readonly string root;
    private readonly string ticket;

    private IsolatedActivation(string id)
    {
        Require(Guid.TryParseExact(id, "N", out _) && GetEnvironmentVariable(Profile) == id, "Missing private profile");
        this.id = id;
        AssertDesktop(GetCurrentThreadId());
        ticket = Path.Combine(Path.GetTempPath(), $"{Prefix}{id}", $"input.{id}");
        root = Path.Combine(GetFolderPath(SpecialFolder.LocalApplicationData), "Nuvio.WinUI", "Preview", "Sandboxes", id);
    }

    private static string CheckImage(string folder)
    {
        var path = new DirectoryInfo(Path.GetFullPath(folder));
        var launcher = new FileInfo(Path.Combine(path.FullName, "Nuvio.Desktop.exe"));
        Require(path.Name == "Nuvio" && path.Parent?.Name == "PFiles64" && !path.FullName.StartsWith(@"\\") &&
            launcher.Exists && !launcher.Attributes.HasFlag(FileAttributes.ReparsePoint),
            "Select the extracted PFiles64/Nuvio directory");
        for (var current = path; current != null; current = current.Parent)
            Require(!current.Attributes.HasFlag(FileAttributes.ReparsePoint), "Unexpected directory redirection");
        var version = FileVersionInfo.GetVersionInfo(launcher.FullName);
        var msi = Path.Combine(path.Parent!.Parent!.FullName, $"Nuvio-Windows-x64-{version.ProductVersion?.Split('+')[0]}.msi");
        Require(File.Exists(msi) && !File.GetAttributes(msi).HasFlag(FileAttributes.ReparsePoint) &&
            WindowsUpdateInstaller.MatchesAdministrativeImage(msi, new Version(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart)),
            "Expected the matching administrative MSI database");
        return path.FullName;
    }

    public static void Run(string folder, ProbeMode mode, string? trayOwner = null)
    {
        Require(Path.GetFileName(Self) == "InstallerImage.exe", "Run the InstallerImage executable directly");
        SetEnvironmentVariable(Image, CheckImage(folder));
        SetEnvironmentVariable("NUVIO_PROBE_MODE", mode.ToString());
        SetEnvironmentVariable("NUVIO_PROBE_TRAY_OWNER", trayOwner);
        string id = Guid.NewGuid().ToString("N");
        SetEnvironmentVariable(Profile, id);
        foreach (var name in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" })
            SetEnvironmentVariable(name, "http://127.0.0.1:1");
        SetEnvironmentVariable("NO_PROXY", "localhost,127.0.0.1");
        var scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Prefix + id));
        var desktop = CreateDesktopW(Prefix + id, 0, 0, 0, 0x1ff, 0);
        if (desktop == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var start = new Startup { Size = Marshal.SizeOf<Startup>(), Desktop = Prefix + id };
            var command = new StringBuilder($"\"{Self}\" --private-desktop {id}");
            if (!CreateProcessW(Self, command, 0, 0, false, 0x08000000, 0, scratch.FullName, ref start, out var child))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            using var thread = new SafeWaitHandle(child.Thread, true);
            using var process = new SafeProcessHandle(child.Process, true);
            Require(WaitForSingleObject(process, 270_000) == 0, "Private desktop test timed out");
            var report = Path.Combine(scratch.FullName, "result.txt");
            if (File.Exists(report)) Console.Write(File.ReadAllText(report));
            Require(GetExitCodeProcess(process, out var exit) && exit == 0, "Private activation checks failed");
            File.Delete(report);
            scratch.Delete();
        }
        finally { CloseDesktop(desktop); }
    }

    public static void Verify(string id)
    {
        var probe = new IsolatedActivation(id);
        using var report = new StreamWriter(Path.Combine(Path.GetDirectoryName(probe.ticket)!, "result.txt"));
        Console.SetOut(report);
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                probe.AssertDesktop(GetCurrentThreadId());
                Require(!Path.Exists(probe.root), "The new test sandbox already exists");
                var image = CheckImage(GetEnvironmentVariable(Image)!);
                switch (GetEnvironmentVariable("NUVIO_PROBE_MODE"))
                {
                    case nameof(ProbeMode.Tray):
                        TrayAcceptance.Verify(image, probe.root, GetEnvironmentVariable("NUVIO_PROBE_TRAY_OWNER"));
                        return;
                    case nameof(ProbeMode.Recovery):
                        InstalledPlayback.Verify(image, recover: true);
                        return;
                    case nameof(ProbeMode.Activation):
                        break;
                    default:
                        throw new InvalidOperationException("Missing private probe mode.");
                }
                if (GetEnvironmentVariable("NUVIO_PLAYBACK_ONLY") != "1")
                {
                    Activation.Verify(image, probe);
                    File.Delete(Path.Combine(probe.root, "instance.lock"));
                    Directory.Delete(probe.root);
                    Console.WriteLine("Verified private shell classes removed. No URL sent to the system resolver.");
                }
                InstalledPlayback.Verify(image);
            }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null)
        {
            report.WriteLine(error);
            ExitCode = 1;
        }
    }

    public SafeProcessHandle Open(string handler)
    {
        // A fresh volatile subtree outside Software\Classes. Neither registered URL
        // handlers nor Windows Default Apps are queried or changed.
        var key = @"Software\" + Prefix + Guid.NewGuid().ToString("N");
        using (File.Open(ticket, FileMode.CreateNew, FileAccess.Write)) { }
        try
        {
            using (var testClass = Volatile(Registry.CurrentUser, key))
            using (var shell = Volatile(testClass, "shell"))
            using (var open = Volatile(shell, "open"))
            using (var command = Volatile(open, "command"))
                command.SetValue("", $"\"{Self}\" --activation-verb {id} {handler} \"%1\"");
            using var readOnly = Registry.CurrentUser.OpenSubKey(key, writable: false)!;
            var result = Activation.Shell(null, readOnly.Handle.DangerousGetHandle(), ticket);
            GC.KeepAlive(readOnly);
            return result;
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
            using var after = Registry.CurrentUser.OpenSubKey(key, false);
            Require(after == null, "Could not remove private class");
        }

        static RegistryKey Volatile(RegistryKey parent, string child) =>
            parent.CreateSubKey(child, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryOptions.Volatile);
    }

    public static void Dispatch(string id, string handler, string file)
    {
        var probe = new IsolatedActivation(id);
        Require(probe.ticket.Equals(file, StringComparison.OrdinalIgnoreCase), "Incorrect private ticket");
        using (File.Open(probe.ticket, FileMode.Open, FileAccess.Read, FileShare.None)) { }
        File.Delete(probe.ticket);
        var image = CheckImage(GetEnvironmentVariable(Image)!);
        var link = Activation.Link(handler);
        Require(AppLink.Parse(link)?.Kind == (handler == "nuvio" ? LinkKind.Downloads : LinkKind.Addon),
            "Test URI would not route in the client");
        var start = new ProcessStartInfo(Path.Combine(image, "Nuvio.Desktop.exe"))
        {
            UseShellExecute = false, WorkingDirectory = image, ArgumentList = { link }
        };
        using var app = Process.Start(start) ?? throw new IOException("Desktop failed to start.");
        if (!File.Exists(probe.ticket + ".pid"))
        {
            File.WriteAllText(probe.ticket + ".tmp", app.Id.ToString());
            File.Move(probe.ticket + ".tmp", probe.ticket + ".pid");
        }
        if (!app.WaitForExit(60_000))
        {
            app.CloseMainWindow();
            if (!app.WaitForExit(5_000)) app.Kill();
            throw new TimeoutException("Client failed to close");
        }
        Require(app.ExitCode == 0, "Client exit failed");
    }

    public Process Owner()
    {
        int pid = 0;
        Require(SpinWait.SpinUntil(() => File.Exists(ticket + ".pid") &&
            int.TryParse(File.ReadAllText(ticket + ".pid"), out pid), 12_000), "Shell did not start the isolated verb");
        return Process.GetProcessById(pid);
    }

    public void CheckOwner(nint window)
    {
        AssertDesktop(GetWindowThreadProcessId(window, 0));
        Require(File.Exists(Path.Combine(root, "instance.ipc")), "Missing sandbox IPC endpoint");
    }

    public void CheckShutdown()
    {
        Require(!File.Exists(Path.Combine(root, "instance.ipc")), "IPC still present after exit");
        Require(Directory.GetFileSystemEntries(root) is [var remaining] && Path.GetFileName(remaining) == "instance.lock",
            "Unexpected profile state in a sign-in-only test");
        File.Delete(ticket + ".pid");
    }

    private void AssertDesktop(uint thread)
    {
        var name = new StringBuilder(128);
        Require(GetUserObjectInformationW(GetThreadDesktop(thread), 2, name, name.Capacity * 2, out _) &&
            name.ToString() == Prefix + id, "Wrong desktop");
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Startup
    {
        public int Size;
        public nint Reserved;
        public string Desktop;
        public nint Title;
        public uint X, Y, Width, Height, XChars, YChars, Fill, Flags;
        public ushort Show, Reserved2;
        public nint Extra, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Child { public nint Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint security);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, nint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool GetUserObjectInformationW(nint desktop, int index, StringBuilder data, int size, out int needed);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(SafeProcessHandle process, uint timeout);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateProcessW(string path, StringBuilder command, nint process, nint thread, bool inherit,
        uint flags, nint environment, string cwd, ref Startup info, out Child child);
}
