using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Trailers;
using Nuvio.Desktop.Player;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private TrailerView? preview;
    private CancellationTokenSource? hover;
    private bool waitingForPreview;

    internal void EnableTrailers(TrailerPlayback playback)
    {
        preview = new(playback);
        Artwork.Children.Insert(1, preview);
        // Keep the image tint while the trailer buffers, then leave the video colors alone.
        preview.RegisterPropertyChangedCallback(OpacityProperty, (_, _) => UpdateTrailerGlow());
        preview.Changed += UpdateTrailerGlow;
        HeroInfo.PointerEntered += (_, _) => UpdatePreview();
    }

    private void UpdateTrailerGlow()
    {
        HeroGlow.Opacity = preview is { Active: true, Opacity: > 0 } ? 0 : 1;
        UpdateGlowActivity();
        UpdateRotation();
    }

    private async void UpdatePreview()
    {
        var options = model.Settings.Current.Home;
        if (preview == null || !DesktopMotion.Enabled || visibleFeature is not { } card ||
            Feed.VerticalOffset > Hero.ActualHeight / 2 || options.Previews == TrailerPreview.Off ||
            options.Previews == TrailerPreview.OnHover && !reading)
        {
            if (hover != null) StopPreview();
            return;
        }
        // Each entry gets one attempt. A late metadata response must never start the next entry's trailer.
        if (hover != null) return;
        hover = CancellationTokenSource.CreateLinkedTokenSource(model.Lifetime);
        var ct = hover.Token;
        waitingForPreview = true;
        try
        {
            await Task.Delay(options.PreviewDelayMs, ct);
            var clip = await (featuredLoad?.WaitAsync(ct) ?? LoadFeaturedAsync(card, ct));
            if (ct.IsCancellationRequested || visibleFeature != card) return;
            if (clip is { Video: not null }) await preview.PlayAsync(clip);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                waitingForPreview = false;
                UpdateRotation();
            }
        }
    }

    internal void StopPreview()
    {
        hover?.Cancel();
        hover?.Dispose();
        hover = null;
        waitingForPreview = false;
        preview?.Stop();
    }
}
