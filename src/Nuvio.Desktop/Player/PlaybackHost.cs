using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Nuvio.Application.Alignment;
using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Application.Player.Controls;
using Nuvio.Application.Servers;
using Nuvio.Application.Streams;
using Nuvio.Application.Tracking;
using Nuvio.Domain.Streams;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Player;

internal delegate Task<IReadOnlyList<StreamOption>> PlayerStreamLoader(bool next, CancellationToken ct, bool refresh);

/// <summary>Owns the WinUI attachment for a single playback session.</summary>
internal sealed class PlaybackHost
{
    private readonly PlaybackCoordinator coordinator;
    private readonly TrackingService? tracking;
    private readonly ServerPlayback? server;
    private readonly AppWindow? window;
    private readonly SubtitleAlignment? alignment;
    private readonly PlaybackSubtitles? subtitles;
    private TrackingPlayback? reports;
    private Task? close;
    private readonly DispatcherTimer checkpoint = new() { Interval = TimeSpan.FromSeconds(15) };
    private PlayerView? view;
    public bool Failed => view?.Failed == true;
    private bool closing;
    private Task? writing;
    private bool requested;

    public event Action? Back;
    public event Action? ToggleFullscreen;
    public event Action? SaveFailed;
    public event Action? CheckpointSaved;
    public event Action? FinalCheckpointSaved;
    public event Action? ChangeSource;
    public event Action? OpenExternal;
    public bool CanOpenExternal { get; set; }
    public bool CanChangeSource { get; set; }
    public bool CanPlayNext { get; set; }
    public string ExternalPlayerName { get; set; } = "";
    public PlayerStreamLoader? LoadStreamsAsync { get; set; }
    public Action<bool, StreamPlan>? PlayStream { get; set; }
    public string? Guide { get; set; }
    public IReadOnlyList<PlayerChapter> Chapters { get; set; } = [];
    public PlayerSkip? Skip { get; set; }
    public PlayerCustomization Customization { get; set; } = new();
    public PlaybackSleepTimer SleepTimer { get; set; } = new();

    public PlaybackHost(PlaybackCoordinator coordinator, TrackingService? tracking = null,
        ServerPlayback? server = null, AppWindow? window = null, SubtitleAlignment? alignment = null,
        PlaybackSubtitles? subtitles = null)
    {
        this.coordinator = coordinator;
        this.window = window;
        this.alignment = alignment;
        this.subtitles = subtitles;
        this.server = server;
        this.tracking = server == null ? tracking : null;
        checkpoint.Tick += OnCheckpoint;
    }

    public async Task<PlayerView?> OpenAsync(PlaybackRequest request, bool fullscreen)
    {
        var player = await coordinator.OpenAsync(request);
        if (closing) return null;
        view = new(player, request.Session.Title, window, alignment)
        {
            IsFullscreen = fullscreen, ShellSession = request.Session, AddonSubtitles = subtitles
        };
        if (request.Transition is { } previous) view.LastAudibleVolume = previous.LastAudibleVolume;
        view.Customize(Customization, SleepTimer);
        view.ConfigureOverlay(Guide, Chapters, Skip);
        if (CanOpenExternal) view.EnableExternal(ExternalPlayerName, () => OpenExternal?.Invoke());
        if (CanChangeSource) view.EnableChangeSource(() => ChangeSource?.Invoke());
        if (LoadStreamsAsync != null && PlayStream != null)
            view.EnableStreams(LoadStreamsAsync, PlayStream, CanPlayNext);
        view.BackRequested += (_, _) => Back?.Invoke();
        view.FullscreenRequested += (_, _) => ToggleFullscreen?.Invoke();
        view.Paused += OnCheckpoint;
        reports = tracking?.StartPlayback(request.Session);
        view.Sample += Report;
        if (reports != null) view.Seeking += reports.Seek;
        if (server != null) view.Seeking += server.Seek;
        checkpoint.Start();
        return view;
    }

    public PlaybackTransition? CaptureTransition() =>
        view == null || closing ? null : coordinator.CaptureTransition(view.LastAudibleVolume);

    public Task HandoffAsync(PlaybackRequest request, IVideoFileLauncher launcher) =>
        view?.HandoffAsync(async () =>
        {
            var handoff = await coordinator.PrepareHandoffAsync(request);
            return !closing && handoff != null && await handoff.OpenAsync(launcher);
        }) ?? Task.CompletedTask;

    private void Report(PlaybackSnapshot state)
    {
        if (!state.CanReportProgress) return;
        coordinator.Observe(state);
        long position = (long)state.Position.TotalMilliseconds;
        long duration = (long)state.Duration.TotalMilliseconds;
        reports?.Update(position, duration, state.IsPaused, state.IsEnded);
        server?.Update(position, duration, state.IsPaused, state.IsEnded);
    }

    private void OnCheckpoint(object? sender, object args)
    {
        if (closing) return;
        if (writing is { IsCompleted: false })
        {
            requested = true;
            return;
        }
        writing = WriteCheckpointAsync();
    }

    private async Task WriteCheckpointAsync()
    {
        try
        {
            do
            {
                requested = false;
                if (await coordinator.CheckpointAsync())
                {
                    if (closing) FinalCheckpointSaved?.Invoke();
                    else CheckpointSaved?.Invoke();
                }
            } while (requested && !closing);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SaveFailed?.Invoke();
        }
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
        return close ??= ReleaseAsync(exitingApp);
    }

    private async Task ReleaseAsync(bool exitingApp)
    {
        try
        {
            await Task.WhenAll(CloseCoordinatorAsync(exitingApp),
                reports?.DisposeAsync().AsTask() ?? Task.CompletedTask,
                server?.DisposeAsync().AsTask() ?? Task.CompletedTask);
        }
        finally
        {
            alignment?.ReleaseFiles();
            if (subtitles != null) await subtitles.DisposeAsync();
        }
    }

    private async Task CloseCoordinatorAsync(bool exitingApp)
    {
        try
        {
            var release = coordinator.CloseAsync(exitingApp);
            if (writing != null) await writing;
            await release;
            if (coordinator.SavedOnClose) FinalCheckpointSaved?.Invoke();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SaveFailed?.Invoke();
            throw;
        }
    }
}
