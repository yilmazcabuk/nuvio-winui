using Microsoft.UI.Xaml;
using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;

namespace Nuvio.Desktop.Player;

/// <summary>Owns the WinUI attachment for a single playback session.</summary>
internal sealed class PlaybackHost
{
    private readonly PlaybackCoordinator coordinator;
    private readonly DispatcherTimer checkpoint = new() { Interval = TimeSpan.FromSeconds(15) };
    private PlayerView? view;
    private bool closing;
    private bool writing;

    public event Action? Back;
    public event Action? ToggleFullscreen;
    public event Action? SaveFailed;

    public PlaybackHost(PlaybackCoordinator coordinator)
    {
        this.coordinator = coordinator;
        checkpoint.Tick += OnCheckpoint;
    }

    public async Task<PlayerView?> OpenAsync(PlaybackSession session, bool fullscreen)
    {
        var player = await coordinator.OpenAsync(session);
        if (closing) return null;
        view = new(player, session.Title) { IsFullscreen = fullscreen };
        view.BackRequested += (_, _) => Back?.Invoke();
        view.FullscreenRequested += (_, _) => ToggleFullscreen?.Invoke();
        checkpoint.Start();
        return view;
    }

    private async void OnCheckpoint(object? sender, object args)
    {
        if (writing || closing) return;
        writing = true;
        try { await coordinator.CheckpointAsync(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!closing) SaveFailed?.Invoke();
        }
        finally { writing = false; }
    }

    public Task CloseAsync()
    {
        if (!closing)
        {
            closing = true;
            checkpoint.Stop();
            checkpoint.Tick -= OnCheckpoint;
            view?.Detach();
        }
        return coordinator.CloseAsync();
    }
}
