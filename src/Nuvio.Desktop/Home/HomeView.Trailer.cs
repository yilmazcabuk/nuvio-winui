using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Trailers;
using Nuvio.Desktop.Player;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private TrailerView? preview;
    private CancellationTokenSource? hover;

    internal void EnableTrailers(TrailerPlayback playback)
    {
        preview = new(playback);
        Artwork.Children.Insert(1, preview);
        // Keep the image tint while the trailer buffers, then leave the video colors alone.
        preview.RegisterPropertyChangedCallback(OpacityProperty, (_, _) => UpdateTrailerGlow());
        preview.Changed += UpdateTrailerGlow;
        HeroInfo.PointerEntered += async (_, _) => await HoverAsync();
        HeroInfo.PointerExited += (_, _) => StopPreview();
        Feed.ViewChanged += (_, _) => { if (Feed.VerticalOffset > Hero.ActualHeight / 2) StopPreview(); };
    }

    private void UpdateTrailerGlow()
    {
        HeroGlow.Opacity = preview is { Active: true, Opacity: > 0 } ? 0 : 1;
        UpdateGlowActivity();
    }

    private async Task HoverAsync()
    {
        if (preview == null || !DesktopMotion.EffectsEnabled || visibleFeature is not { } card) return;
        StopPreview();
        hover = CancellationTokenSource.CreateLinkedTokenSource(model.Lifetime);
        var ct = hover.Token;
        try
        {
            await Task.Delay(850, ct);
            var clip = await (featuredLoad?.WaitAsync(ct) ?? LoadFeaturedAsync(card, ct));
            if (ct.IsCancellationRequested || visibleFeature != card) return;
            if (clip is { Video: not null }) await preview.PlayAsync(clip);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException) { }
    }

    internal void StopPreview()
    {
        hover?.Cancel();
        hover?.Dispose();
        hover = null;
        preview?.Stop();
    }
}
