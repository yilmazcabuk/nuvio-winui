using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private bool updatingFilters;
    private CatalogShelf? selectedCatalog;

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
        Discover.Visibility = ReferenceEquals(active, SearchTab) && string.IsNullOrWhiteSpace(Query.Text)
            ? Visibility.Visible : Visibility.Collapsed;
        if (Discover.Visibility != Visibility.Visible) return;
        updatingFilters = true;
        var genre = Genres.SelectedItem;
        var rows = model.Catalogs.ToList();
        Providers.ItemsSource = rows.Select(s => s.Heading).Prepend(UiStrings.Current[LabelKey.DiscoverCatalog]).ToArray();
        Providers.SelectedIndex = selectedCatalog == null ? 0 : rows.IndexOf(selectedCatalog) + 1;
        var tags = model.Shelf.Concat(model.Tracked).Concat(rows.SelectMany(row => row.Items))
            .SelectMany(c => c.Entry.Title.Genres).Distinct(StringComparer.OrdinalIgnoreCase).Order().Prepend(UiStrings.Current[LabelKey.DiscoverAllGenres]).ToArray();
        Genres.ItemsSource = tags;
        Genres.SelectedIndex = Math.Max(0, Array.IndexOf(tags, genre as string ?? ""));
        if (Kinds.SelectedIndex == -1) Kinds.SelectedIndex = 0;
        updatingFilters = false;
        ApplyFilters();
    }

    private void FilterChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!updatingFilters) ApplyFilters();
    }

    private void ApplyFilters()
    {
        selectedCatalog = model.Catalogs.ElementAtOrDefault(Providers.SelectedIndex - 1);
        model.FilterCatalogs(selectedCatalog, Kinds.SelectedIndex switch { 1 => "movie", 2 => "series", _ => null },
            Genres.SelectedIndex > 0 ? Genres.SelectedItem as string : null);
        NextPage.Content = selectedCatalog?.Action;
        NextPage.Visibility = selectedCatalog?.ActionVisible ?? Visibility.Collapsed;
    }

    private void LoadCatalogPage(object sender, RoutedEventArgs args)
    {
        if (selectedCatalog == null) return;
        NextPage.Visibility = Visibility.Collapsed;
        model.More(selectedCatalog);
    }
}
