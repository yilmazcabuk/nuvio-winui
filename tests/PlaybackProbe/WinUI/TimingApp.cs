using System.Diagnostics;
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
        if (command is not [_, "--check-dxgi", var path] || !Path.IsPathFullyQualified(path) ||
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
            results.Add($"Window {window.AppWindow.Size.Width}x{window.AppWindow.Size.Height}");
            // Read the engine on a worker without recording UI callbacks or blocking the XAML dispatcher.
            await Task.Run(() => MeasureAsync(video, results));
            Environment.ExitCode = 0;
        }
        catch (Exception error) { results.Add($"Failed: {error.GetType().Name}"); }
        finally
        {
            view?.Detach();
            if (video != null) await video.DisposeAsync();
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "dxgi-timing.txt"), results);
            window.Close();
            Exit();
        }
    }

    private static async Task MeasureAsync(FlyleafPlayer video, List<string> results)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (video.Snapshot is not { IsReady: true, IsPaused: true })
        {
            if (video.Snapshot.Error != null) throw new InvalidOperationException();
            await Task.Delay(10, timeout.Token);
        }
        var engine = DxgiTrace.Engine(video);
        var trace = new DxgiTrace();
        var until = Math.Min(6, video.Snapshot.Duration.TotalSeconds * .8);
        if (until < 2) throw new ArgumentException("Use a longer local test clip.");
        video.SetPaused(false);
        while (true)
        {
            var state = video.Snapshot;
            if (state.Error != null) throw new InvalidOperationException();
            if (state.Position.TotalSeconds >= 1) trace.Record(engine.Renderer.SwapChain.GetFrameStatistics());
            if (state.Position.TotalSeconds >= until) break;
            await Task.Delay(4, timeout.Token);
        }
        results.Add($"Source {engine.Video.Width}x{engine.Video.Height} fps={engine.Video.FPS}");
        results.Add($"Hardware decode={video.HardwareEnabled} HDR output={video.HdrActive} CPU frame misses={DxgiTrace.Missed(engine)}");
        results.AddRange(trace.Describe());
    }
}
