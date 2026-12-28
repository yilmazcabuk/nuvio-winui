using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

internal sealed partial class HomeViewModel
{
    private IReadOnlyList<LibraryEntry> savedEntries = [];
    internal string? LibraryKind { get; private set; }
    internal string? LibraryGenre { get; private set; }
    private string[]? libraryGenres;
    internal IReadOnlyList<string> LibraryGenres => libraryGenres ??= entries.Where(entry => entry.InLibrary)
        .SelectMany(entry => entry.Title.Genres).Where(genre => !string.IsNullOrWhiteSpace(genre))
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
    internal int LibraryCount { get; private set; }

    private void RefreshLibraryOptions()
    {
        // Don't enumerate every genre on startup. Build the menu on demand, independently of the active filters.
        libraryGenres = null;
        LibraryCount = entries.Count(entry => entry.InLibrary);
        if (LibraryGenre != null)
            LibraryGenre = LibraryGenres.FirstOrDefault(genre => string.Equals(genre, LibraryGenre, StringComparison.OrdinalIgnoreCase));
    }

    private void ProjectSaved()
    {
        savedEntries = LibraryQuery.Saved(entries, Settings.Current);
        // An empty profile can already have a featured shelf from a catalog.
        Saved = savedEntries.Count > 0 && ReferenceEquals(savedEntries, entries) ? Shelf : Cards(savedEntries);
    }

    internal async Task SaveLibraryPreferencesAsync(LibrarySort sort, LibraryFilter filter)
    {
        var original = Settings.Current;
        if (original.Sort == sort && original.Filter == filter) return;
        await Settings.SaveDraftAsync(original, original with { Sort = sort, Filter = filter }, Lifetime);
        if (Lifetime.IsCancellationRequested) return;

        // Only the saved shelf and Library grid depend on these two profile preferences.
        ProjectSaved();
        OnPropertyChanged(nameof(Saved));
        OnPropertyChanged(nameof(HasSaved));
        if (!searching) FilterResults();
        RequestSync(ProfileResources.Preferences);
    }

    internal void FilterLibrary(string? kind, string? genre)
    {
        if (LibraryKind == kind && LibraryGenre == genre) return;
        LibraryKind = kind;
        LibraryGenre = genre;
        if (!searching) FilterResults();
    }

    private IReadOnlyList<TitleCard> LibraryCards()
    {
        var matches = LibraryQuery.Search(savedEntries, search);
        if (LibraryKind == null && LibraryGenre == null)
            return ReferenceEquals(matches, savedEntries) ? Saved : Cards(matches);

        return matches.Where(entry =>
            (LibraryKind == null || entry.Title.CatalogType() == LibraryKind) &&
            (LibraryGenre == null || entry.Title.Genres.Contains(LibraryGenre, StringComparer.OrdinalIgnoreCase)))
            .Select(entry => new TitleCard(entry)).ToArray();
    }
}
