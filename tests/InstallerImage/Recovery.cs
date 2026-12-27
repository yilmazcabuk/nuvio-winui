using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows.Automation;

internal static class Recovery
{
    public static byte[] Snapshot(string folder) => SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, "instance.ipc")));

    public static void Interrupt(string folder, Process app, ProcessStartInfo start, nint window)
    {
        AssertLocked(folder);
        var marker = Snapshot(folder);
        var follower = new ProcessStartInfo(start.FileName)
        {
            UseShellExecute = false,
            WorkingDirectory = start.WorkingDirectory,
            ArgumentList = { "--guest" }
        };
        foreach (var pair in start.Environment) follower.Environment[pair.Key] = pair.Value;
        using var second = Process.Start(follower) ?? throw new IOException("Could not start a second guest.");
        if (!second.WaitForExit(12_000))
        {
            second.Kill();
            throw new InvalidOperationException("Another client became a writer.");
        }
        if (second.ExitCode != 0 || !Snapshot(folder).SequenceEqual(marker))
            throw new InvalidOperationException("The original IPC owner changed.");
        AssertLocked(folder);
        Console.WriteLine("Second guest forwarded to the same IPC owner. Exclusive byte range remained locked.");

        // Terminate only the specific child launched here, after verifying the registered
        // test profile and matching foreground window on the private desktop.
        if (app.HasExited || window != Activation.ClientWindow(app.Id) ||
            !Guid.TryParseExact(start.Environment["NUVIO_TEST_PROFILE"], "N", out var id) ||
            Path.GetFileName(folder) != id.ToString("N"))
            throw new InvalidOperationException("Lost ownership of the test process.");
        app.Kill();
        if (!app.WaitForExit(10_000) || app.ExitCode == 0 || !Snapshot(folder).SequenceEqual(marker))
            throw new InvalidOperationException("The forced exit did not leave the expected stale IPC descriptor.");
        using var file = OpenLock(folder);
        file.Lock(0, long.MaxValue);
        file.Unlock(0, long.MaxValue);
        Console.WriteLine("Forced exit left the previous descriptor and released the profile lock.");
    }

    public static void Resume(string folder, byte[] previous, nint window)
    {
        AssertLocked(folder);
        if (Snapshot(folder).SequenceEqual(previous)) throw new InvalidDataException("Stale IPC endpoint survived restart.");
        var root = AutomationElement.FromHandle(window);
        var id = new PropertyCondition(AutomationElement.AutomationIdProperty, "ResumeOnLaunch");
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(12))
        {
            if (root.FindFirst(TreeScope.Descendants, id) is { Current.IsEnabled: true } action &&
                action.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern))
            {
                ((InvokePattern)pattern).Invoke();
                Console.WriteLine("A fresh owner replaced stale IPC. Invoked the Guest resume button after restart.");
                return;
            }
            Thread.Sleep(120);
        }
        throw new TimeoutException("The recovered profile did not present a resume action.");
    }

    private static FileStream OpenLock(string folder) =>
        File.Open(Path.Combine(folder, "instance.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

    internal static void AssertLocked(string folder)
    {
        using var file = OpenLock(folder);
        try { file.Lock(0, long.MaxValue); }
        catch (IOException error) when ((error.HResult & 0xffff) == 33) { return; }
        file.Unlock(0, long.MaxValue);
        throw new InvalidDataException("The active client did not hold an exclusive profile lock.");
    }
}
