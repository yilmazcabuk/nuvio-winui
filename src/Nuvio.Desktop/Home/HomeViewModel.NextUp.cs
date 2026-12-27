using Nuvio.Application.Library;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

internal sealed partial class HomeViewModel
{
    private readonly Dictionary<string, LibraryEntry> suggestions = new(StringComparer.Ordinal);
    private IReadOnlyList<LibraryEntry> resumes = [];
    private CancellationTokenSource? resolving;

    public event Action<string?>? ContinuationChanged;

    public async void RefreshNextUp()
    {
        resolving?.Cancel();
        suggestions.Clear();
        var preferences = Settings.Current;
        Recent = preferences.ShowContinueWatching ? new(resumes.Select(entry => new ContinuationCard(entry, Layout, preferences))) : [];
        Upcoming = [];
        OnPropertyChanged(nameof(Recent));
        OnPropertyChanged(nameof(Upcoming));
        OnPropertyChanged(nameof(HasRecent));
        OnPropertyChanged(nameof(HasUpcoming));
        ContinuationChanged?.Invoke(null);
        if (Lifetime.IsCancellationRequested || !preferences.ShowContinueWatching || catalog.Current == null) return;
        var artwork = preferences.UseEpisodeThumbnails && preferences.WatchStyle != ContinueWatchingStyle.Poster;
        var partials = new Dictionary<string, ContinuationCard>(StringComparer.Ordinal);
        if (artwork)
            foreach (var card in Recent)
                if (card.Entry.Progress?.Session.SeasonNumber != null)
                    partials.TryAdd(card.Entry.Title.ContentId, card);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        resolving = request;
        try
        {
            await foreach (var item in nextUp.ResolveAsync(entries, Settings.HiddenNextUp, request.Token,
                preferences.ShowUnairedNextUp, preferences.PreferFurthestEpisode, artwork, preferences.ShowPremieres))
            {
                if (request.IsCancellationRequested) return;
                if (item.ResumeMetadata is { } episode)
                {
                    if (partials.TryGetValue(item.Title.ContentId, out var card)) card.ShowResumeArtwork(episode);
                    continue;
                }
                suggestions[item.Title.ContentId] = item;
                // Preserve existing containers, artwork and scroll position as each provider reply arrives.
                var previous = HasRecent;
                var hadUpcoming = HasUpcoming;
                if (resumes.Count != 0 && item.Progress is { IsCompleted: false })
                {
                    var prior = Recent.FirstOrDefault(card => ReferenceEquals(card.Entry.Progress, item.Progress));
                    if (prior != null) Recent.Remove(prior);
                }
                var row = LibraryQuery.SeparateUpcoming(item, preferences.WatchOrder) ? Upcoming : Recent;
                var index = LibraryQuery.NextUpPosition(row.Select(card => card.Entry), item, preferences.WatchOrder);
                if (index >= 0) row.Insert(index, new(item, Layout, preferences));
                if (previous != HasRecent) OnPropertyChanged(nameof(HasRecent));
                if (hadUpcoming != HasUpcoming) OnPropertyChanged(nameof(HasUpcoming));
                ContinuationChanged?.Invoke(item.Title.ContentId);
            }
            if (nextUp.NextRefreshDelay is { } delay)
            {
                await Task.Delay(delay, request.Token);
                if (!request.IsCancellationRequested) RefreshNextUp();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(request, resolving)) resolving = null;
        }
    }

}
