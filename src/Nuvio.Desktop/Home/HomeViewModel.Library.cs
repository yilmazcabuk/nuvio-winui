using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Domain.Library;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

internal readonly record struct LibraryPreview(LibrarySort Sort, LibraryFilter Filter, string? Kind, string? Genre);

internal sealed partial class HomeViewModel
{
    private IReadOnlyList<LibraryEntry> savedEntries = [];
    internal PersonalLibrary Personal => library.Personal;
    internal SavedLibraryView? ActiveView { get; private set; }
    private (string? Kind, string? Genre) regularFilters;
    public CollectionShelf[] PinnedViews { get; private set; } = [];

    internal LibraryCustomization GridAppearance => ActiveView is { } view
        ? Settings.Current.Library with { Style = view.Style, PosterWidth = view.PosterWidth }
        : Settings.Current.Library;

    private async Task RestorePersonalLibraryAsync()
    {
        try { await Personal.LoadAsync(Lifetime); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            Error = "Saved views and artwork couldn't be loaded on this PC.";
        }
    }

    private void ProjectViews()
    {
        if (Personal.Current.Views.Length == 0 && PinnedViews.Length == 0) return;
        PinnedViews = Personal.Current.Views.Where(view => view.PinToHome)
            .Select(view => new CollectionShelf(view.Name, LibraryQuery.SavedView(entries, view)
                .Select(entry => new TitleCard(entry)).ToArray(), $"view-{view.Id:N}"))
            .Where(row => row.Items.Length > 0).ToArray();
        OnPropertyChanged(nameof(PinnedViews));
    }

    internal void SelectView(SavedLibraryView? view)
    {
        if (ActiveView == null) regularFilters = (LibraryKind, LibraryGenre);
        ActiveView = view;
        (LibraryKind, LibraryGenre) = view == null ? regularFilters : (view.Kind, view.Genre);
        if (!searching) FilterResults();
    }

    internal async Task EditViewsAsync(SavedLibraryView view, bool remove)
    {
        await Personal.EditAsync(data => remove ? data.Delete(view.Id) : data.Save(view), Lifetime);
        if (!Lifetime.IsCancellationRequested) ProjectViews();
    }

    internal bool HasNewEpisode(LibraryEntry entry) => entry.Title.CatalogType() == "series" &&
        suggestions.TryGetValue(entry.Title.ContentId, out var suggestion) && !suggestion.IsUpcoming &&
        suggestion.NextEpisode != null;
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
        if (ActiveView == null && LibraryGenre != null)
            LibraryGenre = LibraryGenres.FirstOrDefault(genre => string.Equals(genre, LibraryGenre, StringComparison.OrdinalIgnoreCase));
    }

    private void ProjectSaved()
    {
        ProjectViews();
        savedEntries = LibraryQuery.Saved(entries, Settings.Current);
        // An empty profile can already have a featured shelf from a catalog.
        Saved = savedEntries.Count > 0 && ReferenceEquals(savedEntries, entries) ? Shelf : Cards(savedEntries);
    }

    internal async Task SaveLibraryPreferencesAsync(LibrarySort sort, LibraryFilter filter)
    {
        // Refinements to a named view are temporary until explicitly saved.
        if (ActiveView is { } view)
        {
            ActiveView = view with { Sort = sort, Filter = filter };
            if (!searching) FilterResults();
            return;
        }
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

    internal LibraryPreview CurrentLibrary => new(ActiveView?.Sort ?? Settings.Current.Sort,
        ActiveView?.Filter ?? Settings.Current.Filter, LibraryKind, LibraryGenre);

    internal IEnumerable<LibraryEntry> PreviewLibrary(LibraryPreview choice)
    {
        var settings = Settings.Current;
        var ordered = choice.Sort == settings.Sort && choice.Filter == settings.Filter
            ? savedEntries
            : LibraryQuery.Saved(entries, settings with { Sort = choice.Sort, Filter = choice.Filter });
        var matches = LibraryQuery.FilterSaved(ordered, search, choice.Kind, choice.Genre);
        return LibraryQuery.FilterYears(matches, ActiveView?.FromYear, ActiveView?.ThroughYear);
    }

    private IReadOnlyList<TitleCard> LibraryCards()
    {
        var matches = PreviewLibrary(CurrentLibrary);
        return ReferenceEquals(matches, savedEntries) ? Saved : matches.Select(entry => new TitleCard(entry)).ToArray();
    }
}
