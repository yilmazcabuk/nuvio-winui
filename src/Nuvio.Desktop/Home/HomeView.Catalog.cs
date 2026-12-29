using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private bool updatingFilters;
    private CatalogShelf? selectedCatalog;
    private IReadOnlyList<CatalogShelf>? displayedCatalogs;
    private (string Query, bool HasItems)? shownSearch;
    private bool searchRevealQueued;
    private bool filtersOpen;
    private readonly ScrollPaging resultPaging;

    private void WatchCatalog(object sender, RoutedEventArgs args)
    {
        var grid = (GridView)sender;
        if (grid.Tag is ScrollPaging) return;
        var paging = new ScrollPaging(grid, horizontal: true, () =>
        {
            if (!ShowingHome || grid.DataContext is not CatalogShelf { CanPage: true } shelf) return;
            var top = grid.TransformToVisual(Feed).TransformPoint(default).Y;
            if (top < Feed.ViewportHeight && top + grid.ActualHeight > 0) model.PageShelf(shelf);
        });
        grid.Tag = paging;
        // A short or overlapping page can leave the scrollable extent unchanged.
        CatalogShelf? observed = null;
        grid.DataContextChanged += (_, _) => Observe(grid.IsLoaded ? grid.DataContext as CatalogShelf : null);
        grid.Loaded += (_, _) => Observe(grid.DataContext as CatalogShelf);
        grid.Unloaded += (_, _) => Observe(null);
        Observe(grid.DataContext as CatalogShelf);

        void Observe(CatalogShelf? shelf)
        {
            if (observed == shelf) return;
            if (observed != null) observed.PropertyChanged -= Changed;
            observed = shelf;
            if (observed == null) return;
            observed.PropertyChanged += Changed;
            paging.Check();
        }
        void Changed(object? source, System.ComponentModel.PropertyChangedEventArgs change) => paging.Check();
    }

    private void RetryShelf(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: CatalogShelf shelf }) model.PageShelf(shelf, retry: true);
    }

    private void RetryResults(object sender, RoutedEventArgs args) => model.PageResults(retry: true);

    private void UpdatePaging()
    {
        var busy = active == SearchTab && model.Paging;
        PageProgress.IsActive = busy;
        PageProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        PageRetry.Visibility = active == SearchTab && !busy && model.CanRetryPage ? Visibility.Visible : Visibility.Collapsed;
        if (active == SearchTab && !busy) resultPaging.Check();
    }

    private void ResultSizeChanged(object sender, SizeChangedEventArgs args)
    {
        var width = Math.Max(0, args.NewSize.Width - 16);
        ResultHeader.Width = SearchHint.Width = width;
        UpdateFilterLayout();
        SizeLibraryItems();
    }

    private void ShowFilters(object sender, RoutedEventArgs args)
    {
        filtersOpen = !filtersOpen;
        UpdateFilterLayout();
        if (filtersOpen) FilterBar.StartBringIntoView();
    }

    private void UpdateFilterLayout()
    {
        var compact = ResultHeader.Width < 510;
        ToggleFilters.Visibility = compact ? Discover.Visibility : Visibility.Collapsed;
        FilterBar.Visibility = !compact || filtersOpen ? Visibility.Visible : Visibility.Collapsed;
        FilterBar.Orientation = compact ? Orientation.Vertical : Orientation.Horizontal;
        Kinds.Width = compact ? double.NaN : 124;
        Providers.Width = compact ? double.NaN : 190;
        Genres.Width = compact ? double.NaN : 158;
        var count = (Kinds.SelectedIndex > 0 ? 1 : 0) + (Providers.SelectedIndex > 0 ? 1 : 0) +
            (Genres.SelectedIndex > 0 ? 1 : 0);
        var title = UiStrings.Current[LabelKey.WindowsFilters];
        ToggleFilters.Content = count == 0 ? title : $"{title} ({count})";
    }

    private void BrowseCatalog(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: CatalogShelf shelf }) return;
        updatingFilters = true;
        selectedCatalog = shelf;
        Kinds.SelectedIndex = 0;
        if (Genres.Items.Count > 0) Genres.SelectedIndex = 0;
        updatingFilters = false;
        ShowPage(SearchTab);
    }

    private sealed class CatalogChoice(CatalogShelf? shelf, string label)
    {
        public CatalogShelf? Shelf => shelf;
        public override string ToString() => label;
    }

    private static IEnumerable<CatalogChoice> CatalogChoices(IReadOnlyList<CatalogShelf> rows)
    {
        // WinUI can loop opening a ComboBox with equal string items. Keep shelf identity
        // separate from the display name, even across providers with identical catalogs.
        var all = UiStrings.Current[LabelKey.DiscoverCatalog];
        yield return new(null, all);
        var counts = rows.CountBy(row => row.Heading, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { all };
        foreach (var row in rows)
        {
            var name = row.Heading;
            if (counts[name] > 1)
            {
                var kind = row.Row.Request.Catalog.Type == "series" ? LabelKey.MediaSeries : LabelKey.MediaMovies;
                name = $"{name} · {UiStrings.Current[kind]}";
            }
            var label = name;
            for (var i = 2; !used.Add(label); i++) label = $"{name} ({i})";
            yield return new(row, label);
        }
    }

    private void UpdateCatalogFilters()
    {
        var discover = active == SearchTab && string.IsNullOrWhiteSpace(SearchText);
        PageTitle.Text = UiStrings.Current[active == LibraryTab ? LabelKey.ComposeNavLibrary :
            discover ? LabelKey.ComposeSearchDiscoverTitle : LabelKey.ComposeNavSearch];
        Discover.Visibility = discover ? Visibility.Visible : Visibility.Collapsed;
        if (!discover)
        {
            ToggleFilters.Visibility = Visibility.Collapsed;
            UpdatePaging();
            return;
        }
        updatingFilters = true;
        var rows = model.Catalogs;
        if (!ReferenceEquals(rows, displayedCatalogs))
        {
            Providers.ItemsSource = CatalogChoices(rows).ToArray();
            displayedCatalogs = rows;
        }
        Providers.SelectedItem = Providers.Items.Cast<CatalogChoice>().FirstOrDefault(choice => choice.Shelf == selectedCatalog)
            ?? Providers.Items[0];
        UpdateGenres();
        if (Kinds.SelectedIndex == -1) Kinds.SelectedIndex = 0;
        updatingFilters = false;
        ApplyFilters();
    }

    private void UpdateGenres()
    {
        if (active != SearchTab || !string.IsNullOrWhiteSpace(SearchText)) return;
        var tags = model.Shelf.Concat(model.Tracked).Concat(model.Catalogs.SelectMany(row => row.Items))
            .Concat(model.Folders.SelectMany(folder => folder.Items)).SelectMany(c => c.Entry.Title.Genres)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order().Prepend(UiStrings.Current[LabelKey.DiscoverAllGenres]).ToArray();
        if (Genres.ItemsSource is string[] current && current.SequenceEqual(tags)) return;
        var previous = updatingFilters;
        updatingFilters = true;
        var genre = Genres.SelectedItem as string;
        Genres.ItemsSource = tags;
        Genres.SelectedIndex = Math.Max(0, Array.IndexOf(tags, genre ?? ""));
        updatingFilters = previous;
    }

    private void FilterChanged(object sender, SelectionChangedEventArgs args)
    {
        if (updatingFilters) return;
        ApplyFilters();
        if (IsLoaded && Discover.Visibility == Visibility.Visible) RevealResults();
    }

    private void RevealSearchResults()
    {
        // The model signals busy, results and the empty state separately during one query change.
        if (searchRevealQueued || !IsLoaded) return;
        searchRevealQueued = DispatcherQueue.TryEnqueue(ShowSearchGroup);
    }

    private void ShowSearchGroup()
    {
        searchRevealQueued = false;
        var query = SearchText.Trim();
        if (active != SearchTab || query.Length == 0)
        {
            if (shownSearch != null && active == SearchTab) RevealResults();
            shownSearch = null;
            return;
        }
        if (model.SearchProgress == Visibility.Visible && model.Results.Count == 0) return;
        // A provider can append several batches for the same query. Reveal the group only once.
        var key = (query, model.Results.Count != 0);
        if (shownSearch == key) return;
        shownSearch = key;
        RevealResults();
    }

    private void RevealResults()
    {
        if (covered || !IsLoaded) return;
        if (model.SearchNotice == Visibility.Visible) DesktopMotion.Reveal(SearchHint);
        if (model.Results.Count > 0) DesktopMotion.Reveal(ResultGrid);
        else if (model.NoResults == Visibility.Visible) DesktopMotion.Reveal(EmptyResults);
    }

    private void ApplyFilters()
    {
        selectedCatalog = (Providers.SelectedItem as CatalogChoice)?.Shelf;
        model.FilterCatalogs(selectedCatalog, Kinds.SelectedIndex switch { 1 => "movie", 2 => "series", _ => null },
            Genres.SelectedIndex > 0 ? Genres.SelectedItem as string : null);
        UpdatePaging();
        UpdateFilterLayout();
    }
}
