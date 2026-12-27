using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Player;
using Nuvio.Application.Trailers;
using Nuvio.Domain.Metadata;

namespace Nuvio.Desktop.Player;

/// <summary>Attach a preview only while its owner is visible. Keep the artwork until video starts.</summary>
internal sealed class TrailerView : Grid
{
    private readonly TrailerPlayback previews;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private CancellationTokenSource? opening;
    private IVideoPlayer? player;
    private VideoSurface? surface;

    internal TrailerView(TrailerPlayback previews)
    {
        this.previews = previews;
        IsHitTestVisible = false;
        Unloaded += (_, _) => Stop();
        timer.Tick += (_, _) =>
        {
            if (player == null) return;
            var state = player.Snapshot;
            if (state.Error != null || state.IsEnded) Stop();
            else if (state.IsReady && state.Position > TimeSpan.Zero) Opacity = 1;
        };
    }

    internal event Action? Changed;
    internal bool Active => opening != null;
    internal bool Paused { get; private set; }
    internal bool Muted { get; private set; } = true;

    internal async Task PlayAsync(Trailer clip)
    {
        if (!IsLoaded || Active || clip.Video == null) return;
        opening = new();
        var ct = opening.Token;
        Opacity = 0;
        Changed?.Invoke();
        try
        {
            var video = await previews.OpenAsync(clip, ct);
            if (ct.IsCancellationRequested) return;
            if (video == null) { Stop(); return; }
            player = video;
            surface = new();
            surface.LimitPreviewSize();
            surface.SetFit(true);
            Children.Add(surface);
            surface.Attach(video);
            timer.Start();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            if (!ct.IsCancellationRequested) Stop();
        }
    }

    internal void TogglePause()
    {
        if (player == null) return;
        player.SetPaused(Paused = !Paused);
        Changed?.Invoke();
    }

    internal void ToggleMute()
    {
        if (player == null) return;
        Muted = !Muted;
        player.SetVolume(Muted ? 0 : 70);
        Changed?.Invoke();
    }

    internal void Stop()
    {
        if (opening == null) return;
        opening.Cancel();
        opening.Dispose();
        opening = null;
        timer.Stop();
        surface?.Detach();
        Children.Clear();
        surface = null;
        player = null;
        Muted = true;
        Paused = false;
        _ = previews.StopAsync();
        Changed?.Invoke();
    }
}
