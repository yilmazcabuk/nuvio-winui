using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Accounts;
using Nuvio.Application.Localization;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private bool updatingFilters;
    private CatalogShelf? selectedCatalog;
    private (string Query, bool HasItems)? shownSearch;
    private bool searchRevealQueued;
    private bool filtersOpen;

    private void ResultSizeChanged(object sender, SizeChangedEventArgs args)
    {
        var width = Math.Max(0, args.NewSize.Width - 16);
        ResultHeader.Width = SearchHint.Width = width;
        UpdateFilterLayout();

        var columns = width switch { >= 800 => 5, >= 460 => 3, >= 260 => 2, _ => 1 };
        if (LibraryActions.ColumnDefinitions.Count == columns && LibraryActions.RowDefinitions.Count > 0) return;
        LibraryActions.ColumnDefinitions.Clear();
        LibraryActions.RowDefinitions.Clear();
        for (var i = 0; i < columns; i++) LibraryActions.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < LibraryActions.Children.Count; i++)
        {
            var action = (Button)LibraryActions.Children[i];
            if (i % columns == 0) LibraryActions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(action, i % columns);
            Grid.SetRow(action, i / columns);
            action.Height = double.NaN;
            action.MinHeight = 44;
            action.ContentTemplate = (DataTemplate)Microsoft.UI.Xaml.Application.Current.Resources["WrappedControlLabel"];
        }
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

    private void UpdateLibrarySummary()
    {
        var preferences = model.Settings.Current;
        var ui = UiStrings.Current;
        var sort = ui[preferences.Sort switch
        {
            LibrarySort.AddedAscending => LabelKey.LibrarySortAddedAsc,
            LibrarySort.AddedDescending => LabelKey.LibrarySortAddedDesc,
            LibrarySort.TitleAscending => LabelKey.LibrarySortTitleAsc,
            LibrarySort.TitleDescending => LabelKey.LibrarySortTitleDesc,
            _ => LabelKey.SettingsContinueWatchingSortModeDefault
        }];
        var filter = ui[preferences.Filter switch
        {
            LibraryFilter.Watched => LabelKey.LibraryWatchedFilterWatched,
            LibraryFilter.Unwatched => LabelKey.LibraryWatchedFilterUnwatched,
            _ => LabelKey.LibraryWatchedFilterAll
        }];
        LibrarySummary.Text = $"{ui[LabelKey.SettingsContinueWatchingSortModeTitle]} · {sort}    /    {filter}";
        ShowAll.Visibility = preferences.Filter == LibraryFilter.All ? Visibility.Collapsed : Visibility.Visible;
        EmptyResults.Text = active == LibraryTab && !model.Entries.Any(entry => entry.InLibrary)
            ? $"{ui[LabelKey.LibraryEmptyTitle]}\n{ui[LabelKey.WindowsGuestHint]}" : ui[LabelKey.CatalogEmptyTitle];
    }

    private async void ResetFilter(object sender, RoutedEventArgs args)
    {
        ShowAll.IsEnabled = false;
        try
        {
            var original = model.Settings.Current;
            await model.Settings.SaveDraftAsync(original, original with { Filter = LibraryFilter.All }, model.Lifetime);
            if (model.Lifetime.IsCancellationRequested) return;
            model.ApplySettings();
            model.RequestSync(ProfileResources.Preferences);
            if (active == LibraryTab) ResultGrid.Focus(FocusState.Programmatic);
        }
        catch (OperationCanceledException) when (model.Lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            model.Error = UiStrings.Current[LabelKey.WindowsLibraryFilterFailed];
        }
        finally { ShowAll.IsEnabled = true; }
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

    private void UpdateCatalogFilters()
    {
        var discover = active == SearchTab && string.IsNullOrWhiteSpace(SearchText);
        PageTitle.Text = UiStrings.Current[active == LibraryTab ? LabelKey.ComposeNavLibrary :
            discover ? LabelKey.ComposeSearchDiscoverTitle : LabelKey.ComposeNavSearch];
        Discover.Visibility = discover ? Visibility.Visible : Visibility.Collapsed;
        if (!discover)
        {
            ToggleFilters.Visibility = Visibility.Collapsed;
            return;
        }
        updatingFilters = true;
        var genre = Genres.SelectedItem;
        var rows = model.Catalogs.ToList();
        Providers.ItemsSource = rows.Select(s => s.Heading).Prepend(UiStrings.Current[LabelKey.DiscoverCatalog]).ToArray();
        Providers.SelectedIndex = selectedCatalog == null ? 0 : rows.IndexOf(selectedCatalog) + 1;
        var tags = model.Shelf.Concat(model.Tracked).Concat(rows.SelectMany(row => row.Items)).Concat(model.Folders.SelectMany(folder => folder.Items))
            .SelectMany(c => c.Entry.Title.Genres).Distinct(StringComparer.OrdinalIgnoreCase).Order().Prepend(UiStrings.Current[LabelKey.DiscoverAllGenres]).ToArray();
        Genres.ItemsSource = tags;
        Genres.SelectedIndex = Math.Max(0, Array.IndexOf(tags, genre as string ?? ""));
        if (Kinds.SelectedIndex == -1) Kinds.SelectedIndex = 0;
        updatingFilters = false;
        ApplyFilters();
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
        selectedCatalog = model.Catalogs.ElementAtOrDefault(Providers.SelectedIndex - 1);
        model.FilterCatalogs(selectedCatalog, Kinds.SelectedIndex switch { 1 => "movie", 2 => "series", _ => null },
            Genres.SelectedIndex > 0 ? Genres.SelectedItem as string : null);
        NextPage.Content = selectedCatalog?.Action;
        NextPage.Visibility = selectedCatalog?.ActionVisible ?? Visibility.Collapsed;
        UpdateFilterLayout();
    }

    private void LoadCatalogPage(object sender, RoutedEventArgs args)
    {
        if (selectedCatalog == null) return;
        NextPage.Visibility = Visibility.Collapsed;
        model.More(selectedCatalog);
    }
}
