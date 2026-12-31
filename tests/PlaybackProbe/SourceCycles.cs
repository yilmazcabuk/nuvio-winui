using System.Diagnostics;
using System.Globalization;
using Nuvio.Media.Player;

namespace Nuvio.Tests.PlaybackProbe;

internal static class SourceCycles
{
    public static async Task RunAsync(string directory, string runs)
    {
        // Exercise the production adapter and its renderer without opening a profile or a window.
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (!int.TryParse(runs, out int count) || count is < 2 or > 512)
            throw new ArgumentException("Pass a local fixture directory and a cycle count between 2 and 512.");
        var root = Path.GetFullPath(directory);
        var clips = new[] { Path.Combine(root, "pq8.mp4"), Path.Combine(root, "software.mkv") };
        if (root.StartsWith(@"\\", StringComparison.Ordinal) || !clips.All(File.Exists))
            throw new ArgumentException("Generate both local fixtures with New-PlayerFixtures.ps1.");

        using var process = Process.GetCurrentProcess();
        var elapsed = Stopwatch.StartNew();
        var cpu = process.TotalProcessorTime;
        var ready = new List<double>();
        var closing = new List<double>();
        bool exercisedSwitch = false;
        Console.WriteLine("cycle,source,hardware,ready_ms,close_ms,handles,working_set_mib,registered");
        for (int i = 0; i < count; i++)
        {
            int source = i % clips.Length;
            var clock = Stopwatch.StartNew();
            var video = new FlyleafPlayer(clips[source], 1280, 720, paused: true, volume: 0);
            bool hardware;
            double closeAt;
            try
            {
                await WaitFor(() => video.Snapshot is { IsReady: true, IsPaused: true }, "open");
                ready.Add(clock.Elapsed.TotalMilliseconds);
                if (source == 1 && video.HardwareEnabled)
                    throw new InvalidOperationException("The FFV1 fixture did not exercise software decoding.");

                // On hardware-capable systems, require playback to advance in both modes on the same input.
                if (!exercisedSwitch && video.HardwareEnabled)
                {
                    video.SetHardware(false);
                    await WaitFor(() => !video.HardwareEnabled, "disable hardware decoding");
                    await Advance();
                    video.SetPaused(true);
                    await WaitFor(() => video.Snapshot.IsPaused, "pause before decoder change");
                    video.SetHardware(true);
                    await WaitFor(() => video.HardwareEnabled, "restore hardware decoding");
                    exercisedSwitch = true;
                }
                await Advance();
                hardware = video.HardwareEnabled;

                async Task Advance()
                {
                    var target = video.Snapshot.Position + TimeSpan.FromMilliseconds(500);
                    video.SetPaused(false);
                    await WaitFor(() => video.Snapshot.Position >= target, "play");
                    // The renderer can publish dimensions a few frames after initial paused readiness.
                    await WaitFor(() => video.Details is { Width: > 0, Height: > 0 }, "read decoder dimensions");
                    VerifyDetails();
                }

                void VerifyDetails()
                {
                    var (width, height, fps) = source == 0 ? (3840, 2160, 60) : (960, 540, 30);
                    if (video.Details is not { } info || info.Width != width || info.Height != height ||
                        !double.IsFinite(info.FramesPerSecond) || Math.Abs(info.FramesPerSecond - fps) > .01 ||
                        info.Hardware != video.HardwareEnabled ||
                        info.HdrOutput != video.HdrActive)
                        throw new InvalidOperationException($"Cycle {i + 1} reported unexpected video details {video.Details}.");
                }

                async Task WaitFor(Func<bool> done, string step)
                {
                    var deadline = clock.Elapsed + TimeSpan.FromSeconds(15);
                    while (!done())
                    {
                        if (video.Snapshot is { Error: not null } or { IsEnded: true } || clock.Elapsed > deadline)
                            throw new InvalidOperationException($"Cycle {i + 1} failed to {step}.");
                        await Task.Delay(5);
                    }
                }
            }
            finally
            {
                closeAt = clock.Elapsed.TotalMilliseconds;
                await video.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
            }
            closing.Add(clock.Elapsed.TotalMilliseconds - closeAt);
            process.Refresh();
            var registered = FlyleafLib.Engine.Players.Count;
            Console.WriteLine($"{i + 1},{(source == 0 ? "HEVC" : "FFV1")},{hardware}," +
                $"{ready[^1]:F1},{closing[^1]:F1},{process.HandleCount},{process.WorkingSet64 / 1048576},{registered}");
            if (registered != 0) throw new InvalidOperationException("A closed player remained registered.");
        }

        Console.WriteLine($"Hardware → software → hardware {(exercisedSwitch ? "verified" : "unavailable")}");
        Console.WriteLine($"Ready p95 {P95(ready):F1} ms, close p95 {P95(closing):F1} ms, " +
            $"CPU {(process.TotalProcessorTime - cpu).TotalSeconds:F2} s, wall {elapsed.Elapsed.TotalSeconds:F2} s");
        // Let native buffers retire on their normal schedule. Do not force a collection.
        await Task.Delay(TimeSpan.FromSeconds(12));
        process.Refresh();
        Console.WriteLine($"After 12 s idle, handles {process.HandleCount}, " +
            $"working set {process.WorkingSet64 / 1048576} MiB, peak {process.PeakWorkingSet64 / 1048576} MiB, " +
            $"registered {FlyleafLib.Engine.Players.Count}");
    }

    private static double P95(List<double> samples) =>
        samples.Order().ElementAt((int)Math.Ceiling(samples.Count * .95) - 1);
}
