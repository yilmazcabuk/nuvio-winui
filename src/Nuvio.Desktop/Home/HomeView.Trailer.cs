using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Details;
using Nuvio.Application.Trailers;
using Nuvio.Desktop.Player;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private TrailerView? preview;
    private CancellationTokenSource? hover;

    internal void EnableTrailers(TrailerPlayback playback, DetailService service)
    {
        preview = new(playback);
        Artwork.Children.Insert(1, preview);
        // Keep the image tint while the trailer buffers, then leave the video colors alone.
        preview.RegisterPropertyChangedCallback(OpacityProperty, (_, _) => UpdateTrailerGlow());
        preview.Changed += UpdateTrailerGlow;
        HeroInfo.PointerEntered += async (_, _) => await HoverAsync(service);
        HeroInfo.PointerExited += (_, _) => StopPreview();
        Unloaded += (_, _) => StopPreview();
        Feed.ViewChanged += (_, _) => { if (Feed.VerticalOffset > Hero.Height / 2) StopPreview(); };
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.Featured)) StopPreview();
        };
    }

    private void UpdateTrailerGlow()
    {
        HeroGlow.Opacity = preview is { Active: true, Opacity: > 0 } ? 0 : 1;
        UpdateGlowActivity();
    }

    private async Task HoverAsync(DetailService service)
    {
        if (preview == null || covered || settingsOpen || !DesktopMotion.Enabled ||
            active != HomeTab || model.Featured?.Entry is not { File: null } entry) return;
        StopPreview();
        hover = CancellationTokenSource.CreateLinkedTokenSource(model.Lifetime);
        var ct = hover.Token;
        try
        {
            await Task.Delay(850, ct);
            var details = await service.LoadAsync(entry.Title, ct: ct);
            if (ct.IsCancellationRequested || covered || model.Featured?.Entry != entry) return;
            model.Featured.ShowDetails(details.Data.Title);
            if (details.Data.Trailer is { Video: not null } clip) await preview.PlayAsync(clip);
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
