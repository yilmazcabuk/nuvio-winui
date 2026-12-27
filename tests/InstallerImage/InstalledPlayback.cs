using System.Diagnostics;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Playback;
using static System.Environment;

internal static class InstalledPlayback
{
    public static void Verify(string installRoot, bool recover = false)
    {
        var id = Guid.NewGuid().ToString("N");
        var folder = Path.Combine(GetFolderPath(SpecialFolder.LocalApplicationData), "Nuvio.WinUI", "Preview", "Sandboxes", id);
        if (Path.Exists(folder)) throw new IOException("Sandbox already exists.");
        Directory.CreateDirectory(folder);
        var clip = Path.Combine(folder, "resume.mp4");
        var guest = Path.Combine(folder, "Guest");
        using (var input = typeof(InstalledPlayback).Assembly.GetManifestResourceStream("resume.mp4")!)
        using (var output = File.Open(clip, FileMode.CreateNew, FileAccess.Write))
            input.CopyTo(output);

        var start = new ProcessStartInfo(Path.Combine(installRoot, "Nuvio.Desktop.exe"))
        {
            UseShellExecute = false, WorkingDirectory = installRoot,
            ArgumentList = { "--play", clip }
        };
        start.Environment["NUVIO_TEST_PROFILE"] = id;
        start.Environment["PATH"] = SystemDirectory;
        foreach (var key in new[] { "JAVA_HOME", "JDK_HOME", "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ADDITIONAL_DEPS" })
            start.Environment.Remove(key);
        foreach (var proxy in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" })
            start.Environment[proxy] = "http://127.0.0.1:1";
        start.Environment["NO_PROXY"] = "localhost,127.0.0.1";

        // The first run must persist a real timer checkpoint during playback. On
        // restart close well before that timer, testing the final shutdown write.
        var first = Run(resuming: false);
        var next = Run(resuming: true);
        if (next.LastPositionMs <= first.LastPositionMs + 500 || next.LastUpdatedEpochMs <= first.LastUpdatedEpochMs)
            throw new InvalidDataException("Checkpoint did not advance after relaunch.");
        Console.WriteLine($"Offline Flyleaf playback advanced from {first.LastPositionMs} to {next.LastPositionMs} ms across two launches.");
        foreach (var file in new[] { "library-1.json", "resume-1.json", "playback-1.json" })
            File.Delete(Path.Combine(guest, file));
        Directory.Delete(guest);
        File.Delete(Path.Combine(folder, "instance.lock"));
        File.Delete(clip);
        Directory.Delete(folder);
        return;

        PlaybackProgress Read()
        {
            var rows = new JsonPlaybackProgressStore(guest).ReadAsync(1, default).GetAwaiter().GetResult();
            if (rows is not [var row] || row.Session.IsCatalog || row.Session.VideoId != clip ||
                row.Session.ParentMetaId != clip || row.IsCompleted || row.LastPositionMs < 1000 || row.DurationMs != 150_000)
                throw new InvalidDataException("Unexpected offline checkpoint.");
            return row;
        }

        PlaybackProgress Run(bool resuming)
        {
            if (resuming && recover)
            {
                start.ArgumentList.Clear();
                start.ArgumentList.Add("--guest");
            }
            var prior = resuming && recover ? Recovery.Snapshot(folder) : null;
            var elapsed = Stopwatch.StartNew();
            using var app = Process.Start(start) ?? throw new IOException("Could not launch the client.");
            nint window = 0;
            try
            {
                Wait(() => (window = Activation.ClientWindow(app.Id)) != 0 &&
                    File.Exists(Path.Combine(folder, "instance.ipc")), "sandbox window");
                if (prior != null) Recovery.Resume(folder, prior, window);
                Wait(() =>
                {
                    app.Refresh();
                    return app.Modules.OfType<ProcessModule>().Any(module => module.ModuleName == "avcodec-63.dll");
                }, "FFmpeg initialization");

                if (resuming) Thread.Sleep(4_000);
                else Wait(() => File.Exists(Path.Combine(guest, "playback-1.json")), "timer checkpoint");
                if (!resuming) Console.WriteLine($"Timer checkpoint at {Read().LastPositionMs} ms.");

                Activation.CheckRuntime(app, installRoot,
                    @"FFmpeg\avcodec-63.dll", @"FFmpeg\avformat-63.dll", @"FFmpeg\avutil-61.dll");
                Console.WriteLine("Loaded bundled CLR, WinUI and native FFmpeg modules with System32-only PATH.");
                if (recover && !resuming)
                {
                    Wait(() => File.Exists(Path.Combine(guest, "resume-1.json")), "durable launch hint");
                    Recovery.Interrupt(folder, app, start, window);
                    return Read();
                }
                var playTimeBound = elapsed.ElapsedMilliseconds;
                if (!Activation.RequestClose(window) || !app.WaitForExit(15_000) || app.ExitCode != 0 ||
                    File.Exists(Path.Combine(folder, "instance.ipc")))
                    throw new InvalidOperationException("Unclean player shutdown.");
                var saved = Read();
                if (resuming && saved.LastPositionMs <= playTimeBound)
                    throw new InvalidDataException("Second checkpoint could have started at zero.");
                return saved;
            }
            finally
            {
                if (!app.HasExited)
                {
                    if (window != 0 && Activation.ClientWindow(app.Id) == window)
                        Activation.RequestClose(window);
                    if (!app.WaitForExit(5_000)) app.Kill();
                }
            }

            void Wait(Func<bool> condition, string step)
            {
                while (!condition())
                {
                    if (app.HasExited) throw new InvalidOperationException($"Client exited while waiting for {step}.");
                    if (elapsed.Elapsed > TimeSpan.FromSeconds(50)) throw new TimeoutException(step);
                    Thread.Sleep(125);
                }
            }
        }
    }
}
