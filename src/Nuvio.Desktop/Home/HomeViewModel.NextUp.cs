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
        Recent = Cards(resumes);
        NotifyContinuations();
        if (Lifetime.IsCancellationRequested || !Settings.Current.ShowContinueWatching || catalog.Current == null) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
        resolving = request;
        try
        {
            await foreach (var item in nextUp.ResolveAsync(entries, Settings.HiddenNextUp, request.Token))
            {
                if (request.IsCancellationRequested) return;
                suggestions[item.Title.ContentId] = item;
                var remaining = resumes.Where(entry => entry.Completion == null ||
                    !suggestions.ContainsKey(entry.Title.ContentId));
                Recent = Cards(LibraryQuery.ContinueWatching(remaining.Concat(suggestions.Values).ToArray()));
                NotifyContinuations();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(request, resolving)) resolving = null;
        }
    }

    private void NotifyContinuations()
    {
        OnPropertyChanged(nameof(Recent));
        OnPropertyChanged(nameof(HasRecent));
        ContinuationChanged?.Invoke();
    }
}
