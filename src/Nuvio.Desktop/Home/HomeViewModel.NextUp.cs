using Nuvio.Application.Library;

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
        Recent = preferences.ShowContinueWatching ? new(resumes.Select(entry => new ContinuationCard(entry, Layout))) : [];
        Upcoming = [];
        OnPropertyChanged(nameof(Recent));
        OnPropertyChanged(nameof(Upcoming));
        OnPropertyChanged(nameof(HasRecent));
        OnPropertyChanged(nameof(HasUpcoming));
        ContinuationChanged?.Invoke(null);
        if (Lifetime.IsCancellationRequested || !preferences.ShowContinueWatching || catalog.Current == null) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        resolving = request;
        try
        {
            await foreach (var item in nextUp.ResolveAsync(entries, Settings.HiddenNextUp, request.Token,
                preferences.ShowUnairedNextUp, preferences.PreferFurthestEpisode))
            {
                if (request.IsCancellationRequested) return;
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
                if (index >= 0) row.Insert(index, new(item, Layout, preferences.UseEpisodeThumbnails));
                if (previous != HasRecent) OnPropertyChanged(nameof(HasRecent));
                if (hadUpcoming != HasUpcoming) OnPropertyChanged(nameof(HasUpcoming));
                ContinuationChanged?.Invoke(item.Title.ContentId);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(request, resolving)) resolving = null;
        }
    }

}
