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
        if (card is not { NeedsDetails: true }) return;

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
            return result.Data.Trailer;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
