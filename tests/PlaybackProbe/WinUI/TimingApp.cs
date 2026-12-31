using System.Diagnostics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Nuvio.Desktop.Player;
using Nuvio.Media.Player;
using Nuvio.Tests.PlaybackProbe;

namespace Nuvio.Desktop;

/// <summary>Test-only entry point. A silent local fixture uses the normal player view without a profile.</summary>
public partial class App : Microsoft.UI.Xaml.Application
{
    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        Environment.ExitCode = 1;
        var command = Environment.GetCommandLineArgs();
        bool frameStats = command.Length > 3 && command[^1] == "--frame-stats";
        if (frameStats) command = command[..^1];
        var seconds = 6;
        if (command is not [_, "--check-dxgi", var path, ..] || command.Length > 5 ||
            command.Length > 3 && (!int.TryParse(command[3], out seconds) || seconds is < 2 or > 1800) ||
            command.Length == 5 && command[4] != "--fullscreen" || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal) || !File.Exists(path))
        {
            Exit();
            return;
        }

        var window = new Window { Title = "Nuvio DXGI timing test" };
        var results = new List<string>();
        PlayerView? view = null;
        FlyleafPlayer? video = null;
        try
        {
            video = new FlyleafPlayer(path, 1280, 720, paused: true, volume: 0);
            view = new(video, "Test video", window.AppWindow);
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            view.Loaded += (_, _) => loaded.TrySetResult();
            window.Content = view;
            window.Activate();
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (command.Length == 5)
            {
                window.AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
                if (window.AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen)
                    throw new InvalidOperationException("Fullscreen was not granted.");
            }
            results.Add($"{window.AppWindow.Presenter.Kind} {window.AppWindow.Size.Width}x{window.AppWindow.Size.Height}");
            // Read the engine on a worker without recording UI callbacks or blocking the XAML dispatcher.
            await Task.Run(() => MeasureAsync(video, command.Length == 3 ? null : seconds, frameStats, results));
            Environment.ExitCode = 0;
        }
        catch (Exception error) { results.Add($"Failed: {error.GetType().Name}"); }
        finally
        {
            view?.Detach();
            if (video != null)
            {
                var closing = Stopwatch.StartNew();
                await video.DisposeAsync();
                results.Add($"Close={closing.ElapsedMilliseconds}ms registered={FlyleafLib.Engine.Players.Count}");
                if (FlyleafLib.Engine.Players.Count != 0) Environment.ExitCode = 1;
            }
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "dxgi-timing.txt"), results);
            window.Close();
            Exit();
        }
    }

    private static async Task MeasureAsync(FlyleafPlayer video, int? seconds, bool frameStats, List<string> results)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30 + seconds.GetValueOrDefault()));
        while (video.Snapshot is not { IsReady: true, IsPaused: true })
        {
            if (video.Snapshot.Error != null) throw new InvalidOperationException();
            await Task.Delay(10, timeout.Token);
        }
        var engine = DxgiTrace.Engine(video);
        if (frameStats)
        {
            // Flyleaf publishes compositor counters on its UI polling thread. This test process
            // hosts one player and exits after the run. Production keeps polling disabled.
            FlyleafLib.Engine.Config.UIRefresh = true;
            engine.Stats = true;
        }
        var trace = new DxgiTrace();
        var duration = video.Snapshot.Duration.TotalSeconds;
        var until = seconds ?? Math.Min(6, duration * .8);
        if (until < 2 || until >= duration) throw new ArgumentException("Use a longer local test clip.");
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var wall = Stopwatch.StartNew();
        int reportAt = 1;
        video.SetPaused(false);
        while (true)
        {
            var state = video.Snapshot;
            if (state.Error != null) throw new InvalidOperationException();
            if (state.Position.TotalSeconds >= 1) trace.Record(engine.Renderer.SwapChain.GetFrameStatistics());
            if (state.Position.TotalSeconds >= reportAt || state.Position.TotalSeconds >= until)
            {
                process.Refresh();
                results.Add(FormattableString.Invariant(
                    $"At {state.Position.TotalSeconds:F1}s handles={process.HandleCount} RSS={process.WorkingSet64 / 1048576}MiB misses={DxgiTrace.Missed(engine)}"));
                reportAt = (int)state.Position.TotalSeconds + 30;
            }
            if (state.Position.TotalSeconds >= until) break;
            if (state.IsEnded) throw new InvalidOperationException("Playback ended early.");
            await Task.Delay(4, timeout.Token);
        }
        results.Add(FormattableString.Invariant(
            $"Wall={wall.Elapsed.TotalSeconds:F2}s CPU={(process.TotalProcessorTime - cpu).TotalSeconds:F2}s peak={process.PeakWorkingSet64 / 1048576}MiB"));
        results.Add($"Source {engine.Video.Width}x{engine.Video.Height} fps={engine.Video.FPS}");
        results.Add($"Hardware decode={video.HardwareEnabled} HDR output={video.HdrActive} CPU frame misses={DxgiTrace.Missed(engine)}");
        if (frameStats)
            results.Add(engine.Video.FramesDisplayed > 0
                ? $"Flyleaf DWM displayed={engine.Video.FramesDisplayed} dropped={engine.Video.FramesDropped}"
                : "Flyleaf DWM statistics unavailable.");
        results.AddRange(trace.Describe());
    }
}
