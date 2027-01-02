using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

internal readonly record struct LibraryPreview(LibrarySort Sort, LibraryFilter Filter, string? Kind, string? Genre);

internal sealed partial class HomeViewModel
{
    private IReadOnlyList<LibraryEntry> savedEntries = [];
    internal string? LibraryKind { get; private set; }
    internal string? LibraryGenre { get; private set; }
    private string[]? libraryGenres;
    internal IReadOnlyList<string> LibraryGenres => libraryGenres ??= entries.Where(entry => entry.InLibrary)
        .SelectMany(entry => entry.Title.Genres).Where(genre => !string.IsNullOrWhiteSpace(genre))
        .Distinct(LibraryQuery.GenreComparer).Order(LibraryQuery.GenreComparer).ToArray();
    internal int LibraryCount { get; private set; }

    private void RefreshLibraryOptions()
    {
        // Don't enumerate every genre on startup. Build the menu on demand, independently of the active filters.
        libraryGenres = null;
        LibraryCount = entries.Count(entry => entry.InLibrary);
        if (LibraryGenre != null)
        {
            var comparer = LibraryQuery.GenreComparer;
            LibraryGenre = LibraryGenres.FirstOrDefault(genre => comparer.Equals(genre, LibraryGenre));
        }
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

    internal LibraryPreview CurrentLibrary => new(Settings.Current.Sort, Settings.Current.Filter, LibraryKind, LibraryGenre);

    internal IEnumerable<LibraryEntry> PreviewLibrary(LibraryPreview choice)
    {
        var settings = Settings.Current;
        var ordered = choice.Sort == settings.Sort && choice.Filter == settings.Filter
            ? savedEntries
            : LibraryQuery.Saved(entries, settings with { Sort = choice.Sort, Filter = choice.Filter });
        return LibraryQuery.FilterSaved(ordered, search, choice.Kind, choice.Genre);
    }

    private IReadOnlyList<TitleCard> LibraryCards()
    {
        var matches = PreviewLibrary(CurrentLibrary);
        return ReferenceEquals(matches, savedEntries) ? Saved : matches.Select(entry => new TitleCard(entry)).ToArray();
    }
}
