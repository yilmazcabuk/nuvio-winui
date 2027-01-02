using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private bool showingCompactResults;
    private bool CompactResults => active == SearchTab && ResultGrid.ActualWidth > 0 &&
        ResultGrid.ActualWidth / DesktopMotion.SystemSettings.TextScaleFactor < 240;

    internal void RefreshTextScale()
    {
        LayoutNavigation();
        SizeLibraryItems();
    }

    private void ChangeLibraryLayout()
    {
        PreviewLibrary(null);
        var library = active == LibraryTab;
        LibraryTools.Visibility = library ? Visibility.Visible : Visibility.Collapsed;
        DiscoverHeading.Visibility = ResultHeader.Visibility = library ? Visibility.Collapsed : Visibility.Visible;
        ResultGrid.Margin = library ? new Thickness(-8, 14, -8, 0) : default;
        showingCompactResults = CompactResults;
        var (template, panel) = showingCompactResults ? ("CompactResult", "LibraryRows") : !library ? ("LibraryPoster", "DiscoverCovers") :
            LibraryTools.ListView ? ("LibraryRow", "LibraryRows") : ("LibraryPoster", "LibraryCovers");
        ConfigurePosterPresenter(ResultGrid, template == "LibraryPoster");
        ResultGrid.ItemTemplate = (DataTemplate)Resources[template];
        ResultGrid.ItemContainerStyle = (Style)Resources["LibraryItem"];
        ResultGrid.ItemsPanel = (ItemsPanelTemplate)Resources[panel];
    }

    private void ResultsLoaded(object sender, RoutedEventArgs args) => SizeLibraryItems();

    internal void ClearViewSearch()
    {
        Search("");
        SearchContextChanged?.Invoke();
    }

    private void PreviewSizeChanged(object sender, SizeChangedEventArgs args) => SizeLibraryItems();

    private void SizeLibraryItems()
    {
        if (active == HomeTab) return;
        if (showingCompactResults != CompactResults) ChangeLibraryLayout();
        if (LibraryPreviewLayer.Visibility == Visibility.Visible && LibraryPreviewGrid.ItemsPanelRoot is ItemsWrapGrid preview)
            SizePosters(LibraryPreviewGrid, preview, appearance: model.GridAppearance);
        if (showingCompactResults || ResultGrid.ItemsPanelRoot is not ItemsWrapGrid panel) return;
        SizePosters(ResultGrid, panel, appearance: active == LibraryTab ? model.GridAppearance : model.Settings.Current.Library);
    }

    internal void ConfigureFilmography(GridView grid)
    {
        grid.ItemTemplate = (DataTemplate)Resources["LibraryPoster"];
        grid.ItemContainerStyle = (Style)Resources["LibraryItem"];
        ConfigurePosterPresenter(grid, true);
        grid.GettingFocus += FitPosterFocus;
    }

    internal static void SizePosters(GridView grid, ItemsWrapGrid panel, bool showCharacters = false,
        LibraryCustomization? appearance = null)
    {
        // Fit complete columns with room for the native scrollbar.
        if (grid.ActualWidth <= 4) return;
        appearance ??= new();
        var available = grid.ActualWidth - 4;
        var scale = DesktopMotion.SystemSettings.TextScaleFactor;
        var desired = appearance.PosterWidth != 0 ? appearance.PosterWidth + 16 :
            appearance.Style == PosterStyle.Landscape ? 288 : 194;
        var columns = Math.Max(desired == 194 && available >= 276 * scale ? 2 : 1,
            (int)Math.Round(available / (desired * scale)));
        var width = Math.Floor(available / columns);
        var caption = 32 + Math.Ceiling((appearance.Style == PosterStyle.Minimal ? 22 : 41) * scale)
            + (showCharacters ? 3 + Math.Ceiling(18 * scale) : 0);
        var height = Math.Max(90, Math.Round((width - 16) * HomeShelfLayout.Aspect(appearance.Style)) + caption);
        if (panel.ItemWidth == width && panel.ItemHeight == height) return;
        panel.ItemWidth = width;
        panel.ItemHeight = height;
        panel.InvalidateMeasure();
    }

    internal void PreviewLibrary(IEnumerable<LibraryEntry>? entries)
    {
        if (entries == null || active != LibraryTab || !IsLoaded || covered || model.Lifetime.IsCancellationRequested)
        {
            if (LibraryPreviewLayer.Visibility == Visibility.Collapsed) return;
            LibraryPreviewLayer.Visibility = Visibility.Collapsed;
            LibraryPreviewGrid.ItemsSource = null;
            LibraryTools.PreviewCount(null);
            return;
        }

        var matches = entries as IReadOnlyList<LibraryEntry> ?? entries.ToArray();
        LibraryTools.PreviewCount(matches.Count);
        PreviewEmpty.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LibraryPreviewGrid.ItemTemplate = ResultGrid.ItemTemplate;
        LibraryPreviewGrid.ItemsPanel = ResultGrid.ItemsPanel;
        // The preview cannot scroll. Bound the card projections to the visible viewport
        // even for very large libraries, including a partially visible last row.
        var columns = LibraryTools.ListView ? 1 : Math.Max(2, (int)Math.Ceiling((Library.ActualWidth + 16) / 96));
        var rows = Math.Max(1, (int)Math.Ceiling(Library.ActualHeight / 90));
        LibraryPreviewGrid.ItemsSource = matches.Take(columns * rows).Select(entry => new TitleCard(entry)).ToArray();
        LibraryPreviewLayer.Visibility = Visibility.Visible;
    }

    private void RefreshLibrary()
    {
        PreviewLibrary(null);
        if (active == HomeTab) return;
        ((HomeShelfLayout)Resources["ShelfLayout"]).SetGrid(active == LibraryTab ? model.ActiveView : null);
        SizeLibraryItems();
        var empty = active == LibraryTab && model.Results.Count == 0;
        ResultGrid.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        LibraryEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (active != LibraryTab) return;
        LibraryTools.Refresh();
        var firstRun = model.LibraryCount == 0;
        LibraryMessage.Text = UiStrings.Current[firstRun ? LabelKey.LibraryEmptyTitle : LabelKey.CatalogEmptyTitle];
        BrowseTitles.Content = model.Populated == Visibility.Visible
            ? UiStrings.Current[LabelKey.ComposeSearchDiscoverTitle] : model.ProviderLabel;
        EmptySymbol.Glyph = firstRun ? "\uE768" : "\uE721";
        LibraryHint.Visibility = BrowseTitles.Visibility = firstRun ? Visibility.Visible : Visibility.Collapsed;
        ShowAll.Visibility = empty && !firstRun ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DiscoverTitles(object sender, RoutedEventArgs args)
    {
        if (model.Populated == Visibility.Visible) ShowPage(SearchTab);
        else ConfigureProvider(sender, args);
    }

    private async void ResetFilter(object sender, RoutedEventArgs args)
    {
        ShowAll.IsEnabled = false;
        try
        {
            if (model.ActiveView != null) LibraryTools.OpenView(null);
            if (!await LibraryTools.SaveAsync(model.Settings.Current.Sort, LibraryFilter.All) || active != LibraryTab) return;
            model.FilterLibrary(null, null);
            Search("");
            BackChanged?.Invoke();
            ResultGrid.Focus(FocusState.Programmatic);
        }
        finally { ShowAll.IsEnabled = true; }
    }
}
