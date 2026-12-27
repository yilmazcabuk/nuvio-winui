using Microsoft.UI.Xaml;
using Nuvio.Application.Playback;

namespace Nuvio.Desktop.Player;

/// <summary>Owns the WinUI attachment for a single playback session.</summary>
internal sealed class PlaybackHost
{
    private readonly PlaybackCoordinator coordinator;
    private readonly DispatcherTimer checkpoint = new() { Interval = TimeSpan.FromSeconds(15) };
    private PlayerView? view;
    public bool Failed => view?.Failed == true;
    private bool closing;
    private bool writing;
    private bool requested;

    public event Action? Back;
    public event Action? ToggleFullscreen;
    public event Action? SaveFailed;
    public event Action? CheckpointSaved;

    public PlaybackHost(PlaybackCoordinator coordinator)
    {
        this.coordinator = coordinator;
        checkpoint.Tick += OnCheckpoint;
    }

    public async Task<PlayerView?> OpenAsync(PlaybackRequest request, bool fullscreen)
    {
        var player = await coordinator.OpenAsync(request);
        if (closing) return null;
        view = new(player, request.Session.Title) { IsFullscreen = fullscreen };
        view.BackRequested += (_, _) => Back?.Invoke();
        view.FullscreenRequested += (_, _) => ToggleFullscreen?.Invoke();
        view.Paused += OnCheckpoint;
        checkpoint.Start();
        return view;
    }

    private async void OnCheckpoint(object? sender, object args)
    {
        if (closing) return;
        if (writing)
        {
            requested = true;
            return;
        }
        writing = true;
        try
        {
            do
            {
                requested = false;
                if (await coordinator.CheckpointAsync() && !closing) CheckpointSaved?.Invoke();
            } while (requested && !closing);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!closing) SaveFailed?.Invoke();
        }
        finally { writing = false; }
    }

    public Task CloseAsync(bool exitingApp)
    {
        if (!closing)
        {
            closing = true;
            checkpoint.Stop();
            checkpoint.Tick -= OnCheckpoint;
            if (view != null) view.Paused -= OnCheckpoint;
            view?.Detach();
        }
        return coordinator.CloseAsync(exitingApp);
    }
}
