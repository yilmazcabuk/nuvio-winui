using Nuvio.Application.Details;
using Nuvio.Domain.Metadata;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private readonly DetailService? details;
    private FeaturedCard? visibleFeature;
    private CancellationTokenSource? featuredRequest;
    private Task<Trailer?>? featuredLoad;

    private void SetVisibleFeature(FeaturedCard? card)
    {
        if (details == null || model.Lifetime.IsCancellationRequested ||
            card?.Entry.File != null || card?.Entry.Title.CatalogType() == null) card = null;
        if (visibleFeature == card) return;

        StopPreview();
        featuredRequest?.Cancel();
        featuredRequest?.Dispose();
        featuredRequest = null;
        featuredLoad = null;
        visibleFeature = card;
        if (card == null || details == null || !card.NeedsDetails &&
            (!model.Settings.Current.Home.ShowRatings || card.Critics != null || !details.CanLoadTomatometer(card.Entry.Title))) return;

        // A hover can reuse this request. Leaving the artwork only cancels trailer playback.
        featuredRequest = CancellationTokenSource.CreateLinkedTokenSource(model.Lifetime);
        featuredLoad = LoadFeaturedAsync(card, featuredRequest.Token, debounce: true);
    }

    private async Task<Trailer?> LoadFeaturedAsync(FeaturedCard card, CancellationToken ct, bool debounce = false)
    {
        try
        {
            // Skip cards passed over while paging quickly or replacing the initial shelf.
            if (debounce) await Task.Delay(120, ct);
            var result = await details!.LoadAsync(card.Entry.Title, ct: ct);
            if (ct.IsCancellationRequested || visibleFeature != card || model.Featured != card) return null;
            card.ShowDetails(result.Data.Title);
            // Trailer hover should not wait for a missing score.
            if (model.Settings.Current.Home.ShowRatings)
            {
                if (card.Rating.Length == 0) _ = FillRatingAsync(card, result, ct);
                if (card.Critics == null) _ = FillCriticsAsync(card, result, ct);
            }
            return result.Data.Trailer;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private async Task FillCriticsAsync(FeaturedCard card, DetailResult result, CancellationToken ct)
    {
        try
        {
            var score = await details!.TomatometerAsync(result, ct);
            if (score != null && !ct.IsCancellationRequested && visibleFeature == card && model.Featured == card)
                card.ShowCritics(score);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private async Task FillRatingAsync(FeaturedCard card, DetailResult result, CancellationToken ct)
    {
        try
        {
            var score = await details!.MissingRatingAsync(result, ct);
            if (score is > 0 and <= 10 && !ct.IsCancellationRequested && visibleFeature == card && model.Featured == card)
                card.ShowDetails(result.Data.Title with { ImdbRating = score });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
