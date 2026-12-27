using System.Windows.Threading;
using FlyleafLib;

namespace Nuvio.Media.Player;

/// <summary>Flyleaf requires a process-wide STA dispatcher even when its sole visual host is WinUI.</summary>
public static class FlyleafRuntime
{
    private static readonly Lazy<Task<Dispatcher>> Startup = new(Start);

    public static void EnsureStarted() => Startup.Value.GetAwaiter().GetResult();

    private static Task<Dispatcher> Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Engine.Start(new EngineConfig
                {
                    FFmpegPath = Path.Combine(AppContext.BaseDirectory, "FFmpeg"),
                    PluginsPath = Path.Combine(AppContext.BaseDirectory, "Plugins"),
                    UIRefresh = false
                });
                ready.SetResult(Dispatcher.CurrentDispatcher);
                Dispatcher.Run();
            }
            catch (Exception error) { ready.TrySetException(error); }
        }) { IsBackground = true, Name = "Nuvio media dispatcher" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task;
    }
}
