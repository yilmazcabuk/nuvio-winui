using Microsoft.UI.Xaml;
using Nuvio.Application.Party;
using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Application.Servers;
using Nuvio.Application.Tracking;

namespace Nuvio.Desktop.Player;

/// <summary>Owns the WinUI attachment for a single playback session.</summary>
internal sealed class PlaybackHost
{
    private readonly PlaybackCoordinator coordinator;
    private readonly TrackingService? tracking;
    private readonly PartyService? party;
    private readonly ServerPlayback? server;
    private TrackingPlayback? reports;
    private Task? close;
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

    public PlaybackHost(PlaybackCoordinator coordinator, TrackingService? tracking = null, PartyService? party = null,
        ServerPlayback? server = null)
    {
        this.coordinator = coordinator;
        this.server = server;
        this.tracking = server == null ? tracking : null;
        this.party = server == null ? party : null;
        checkpoint.Tick += OnCheckpoint;
    }

    public async Task<PlayerView?> OpenAsync(PlaybackRequest request, bool fullscreen)
    {
        var player = await coordinator.OpenAsync(request);
        if (closing) return null;
        view = new(player, request.Session.Title) { IsFullscreen = fullscreen };
        if (party != null) view.EnableParty(party, request.Session);
        view.BackRequested += (_, _) => Back?.Invoke();
        view.FullscreenRequested += (_, _) => ToggleFullscreen?.Invoke();
        view.Paused += OnCheckpoint;
        reports = tracking?.StartPlayback(request.Session);
        if (reports != null || server != null) view.Sample += Report;
        if (reports != null) view.Seeking += reports.Seek;
        if (server != null) view.Seeking += server.Seek;
        checkpoint.Start();
        return view;
    }

    private void Report(PlaybackSnapshot state)
    {
        long position = (long)state.Position.TotalMilliseconds;
        long duration = (long)state.Duration.TotalMilliseconds;
        reports?.Update(position, duration, state.IsPaused, state.IsEnded);
        server?.Update(position, duration, state.IsPaused, state.IsEnded);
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
            if (view != null)
            {
                view.Paused -= OnCheckpoint;
                view.Sample -= Report;
                if (reports != null) view.Seeking -= reports.Seek;
                if (server != null) view.Seeking -= server.Seek;
                view.Detach();
            }
        }
        return close ??= Task.WhenAll(coordinator.CloseAsync(exitingApp),
            reports?.DisposeAsync().AsTask() ?? Task.CompletedTask,
            server?.DisposeAsync().AsTask() ?? Task.CompletedTask);
    }
}
