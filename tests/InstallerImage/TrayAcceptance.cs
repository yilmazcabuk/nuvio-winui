using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Nuvio.Windows.Integration;

internal static class TrayAcceptance
{
    public static void Verify(string image, string root)
    {
        var guest = Path.Combine(root, "Guest");
        Directory.CreateDirectory(root);
        new WindowsPreferencesStore(root).Save(guest, new WindowsPreferences(CloseToTray: true));
        foreach (var scheme in new[] { "nuvio", "Nuvio.Stremio" })
        {
            using var owner = Start("--guest");
            nint window = 0;
            try
            {
                Wait(() => (window = Activation.ClientWindow(owner.Id)) != 0, "Guest window");
                Activation.CheckRuntime(owner, image);
                var endpoint = Recovery.Snapshot(root);
                var frame = AutomationElement.FromHandle(window);
                Wait(() => Visible(frame, "HomeTab") != null, "Guest home");
                // Test profiles suppress notification area registration. Put the real
                // frame in the hidden state without changing Explorer's notification area.
                ShowWindowAsync(window, 0); // SW_HIDE
                Wait(() => !IsWindowVisible(window), "hidden Guest frame");
                using var sender = Start(Activation.Link(scheme));
                if (!sender.WaitForExit(12_000))
                {
                    sender.Kill();
                    throw new InvalidOperationException("Link started another owner.");
                }
                if (sender.ExitCode != 0 || !endpoint.SequenceEqual(Recovery.Snapshot(root)))
                    throw new InvalidOperationException("Link changed IPC owner.");
                Wait(() => Activation.ClientWindow(owner.Id) == window, "restored Guest frame");
                Wait(() => scheme == "nuvio" ? Visible(frame, "DownloadsBack") != null :
                    Visible(frame, "ProviderAddress") is { } edit &&
                    edit.TryGetCurrentPattern(ValuePattern.Pattern, out var value) &&
                    ((ValuePattern)value).Current.Value == "https://127.0.0.1:1/manifest.json", "link destination");
                Console.WriteLine($"{scheme} restored the same hidden Guest frame and opened its destination.");
                if (!Activation.RequestClose(window) || !owner.WaitForExit(12_000) || owner.ExitCode != 0 ||
                    File.Exists(Path.Combine(root, "instance.ipc")))
                    throw new InvalidOperationException("Closing without a tray did not exit cleanly.");
            }
            finally
            {
                if (!owner.HasExited)
                {
                    if (window != 0 && Activation.ClientWindow(owner.Id) == window) Activation.RequestClose(window);
                    if (!owner.WaitForExit(5_000)) owner.Kill();
                }
            }

            void Wait(Func<bool> complete, string step)
            {
                var elapsed = Stopwatch.StartNew();
                while (!complete())
                {
                    if (owner.HasExited) throw new InvalidOperationException($"Guest exited during {step}.");
                    if (elapsed.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException(step);
                    Thread.Sleep(125);
                }
            }
        }
        Console.WriteLine("Guest exited cleanly when notification area integration was unavailable.");
        var downloads = Path.Combine(guest, "downloads-1");
        if (Directory.Exists(downloads)) Directory.Delete(downloads);
        if (Directory.Exists(guest)) Directory.Delete(guest);
        File.Delete(Path.Combine(root, "windows.json"));
        File.Delete(Path.Combine(root, "instance.lock"));
        Directory.Delete(root);

        Process Start(string argument)
        {
            var start = new ProcessStartInfo(Path.Combine(image, "Nuvio.Desktop.exe"))
            {
                UseShellExecute = false, WorkingDirectory = image, ArgumentList = { argument }
            };
            start.Environment["PATH"] = Environment.SystemDirectory;
            return Process.Start(start) ?? throw new IOException("Could not launch the client.");
        }
    }

    private static AutomationElement? Visible(AutomationElement frame, string id)
    {
        var element = frame.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        return element is { Current.IsOffscreen: false } ? element : null;
    }

    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int show);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
}
