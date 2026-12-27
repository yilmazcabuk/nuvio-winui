using Nuvio.Application.Library;

namespace Nuvio.Desktop.Home;

internal sealed partial class HomeViewModel
{
    private readonly Dictionary<string, LibraryEntry> suggestions = new(StringComparer.Ordinal);
    private IReadOnlyList<LibraryEntry> resumes = [];
    private CancellationTokenSource? resolving;

    public event Action? ContinuationChanged;

    public async void RefreshNextUp()
    {
        resolving?.Cancel();
        suggestions.Clear();
        Recent = new(resumes.Select(entry => new TitleCard(entry)));
        OnPropertyChanged(nameof(Recent));
        OnPropertyChanged(nameof(HasRecent));
        ContinuationChanged?.Invoke();
        if (Lifetime.IsCancellationRequested || !Settings.Current.ShowContinueWatching || catalog.Current == null) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        resolving = request;
        try
        {
            await foreach (var item in nextUp.ResolveAsync(entries, Settings.HiddenNextUp, request.Token))
            {
                if (request.IsCancellationRequested) return;
                suggestions[item.Title.ContentId] = item;
                // Preserve existing containers, artwork and scroll position as each provider reply arrives.
                var previous = HasRecent;
                var prior = Recent.FirstOrDefault(card => card.Entry.Completion?.Key == item.Completion!.Key);
                if (prior != null) Recent.Remove(prior);
                var index = LibraryQuery.NextUpPosition(Recent.Select(card => card.Entry), item);
                if (index >= 0) Recent.Insert(index, new(item));
                if (previous != HasRecent) OnPropertyChanged(nameof(HasRecent));
                ContinuationChanged?.Invoke();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(request, resolving)) resolving = null;
        }
    }

}
