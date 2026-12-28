using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

public sealed partial class LibraryToolbar : UserControl
{
    private HomeViewModel model = null!;
    private bool saving;
    internal bool ListView { get; private set; }
    internal event Action? ViewChanged;

    public LibraryToolbar() => InitializeComponent();

    internal void ReserveFullscreen(bool reserve) => FullscreenGap.Visibility = Show(reserve);

    internal void Attach(HomeView owner, HomeViewModel source)
    {
        model = source;
        Collections.Click += owner.ManageCollections;
        OpenVideo.Click += owner.Pick;
        Downloads.Click += owner.OpenDownloads;
        Calendar.Click += owner.OpenCalendar;
        Providers.Click += owner.ConfigureProvider;
        Plugins.Click += owner.OpenPlugins;
        Servers.Click += owner.OpenServers;
        Cloud.Click += owner.OpenCloud;
        UpdateMode();
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        Heading.FontSize = width < 520 ? 26 : DesignMetrics.Size("CatalogHeadingSize");
        Heading.MaxWidth = Math.Max(76, width * .44);
        Tools.RowSpacing = width < 520 ? 6 : 14;
        Count.Visibility = Show(width >= 460);
        CollectionLabel.Visibility = Show(width >= 730);
        OpenLabel.Visibility = Show(width >= 540);
        Collections.Padding = ActionPadding(width >= 730);
        OpenVideo.Padding = ActionPadding(width >= 540);
        Actions.Spacing = width < 520 ? 4 : 8;
        Scopes.Visibility = Show(width >= 560);
        Kind.Visibility = Show(width < 560);
        var labels = width >= 800;
        FilterLabel.Visibility = SortLabel.Visibility = Show(labels);
        AllTitles.MaxWidth = Movies.MaxWidth = Series.MaxWidth = Math.Clamp((width - (labels ? 506 : 222)) / 3, 88, 132);

        static Thickness ActionPadding(bool text) => text ? new Thickness(16, 0, 16, 0) : new Thickness(10, 0, 10, 0);
    }

    internal void Refresh()
    {
        var ui = UiStrings.Current;
        Count.Text = ui.Count(CountKey.DownloadsTitles, model.Results.Count);
        var selected = model.LibraryKind switch { "movie" => Movies, "series" => Series, _ => AllTitles };
        foreach (var tab in new[] { AllTitles, Movies, Series })
        {
            tab.Foreground = Brush(tab != selected ? "SecondaryText" :
                ProfileAppearance.Contrast.HighContrast ? "SelectionForeground" : "PrimaryText");
            if (tab == selected) tab.Background = Brush("GlassSelection");
            else tab.ClearValue(BackgroundProperty);
            Label(tab, (string)tab.Content, tab == selected);
        }

        KindLabel.Text = (string)selected.Content;
        Label(Kind, KindLabel.Text);
        var settings = model.Settings.Current;
        var filters = new List<string>();
        if (settings.Filter != LibraryFilter.All)
            filters.Add(LibraryOptions.FilterChoices.First(choice => choice.Value == settings.Filter).Label);
        if (model.LibraryGenre != null) filters.Add(model.LibraryGenre);
        FilterLabel.Text = filters.Count == 0 ? ui[LabelKey.WindowsFilters] : string.Join(" · ", filters);
        MarkTool(Filter, FilterActive, filters.Count != 0);
        Label(Filter, filters.Count == 0 ? FilterLabel.Text : $"{ui[LabelKey.WindowsFilters]} · {FilterLabel.Text}");
        var order = LibraryOptions.SortChoices.First(choice => choice.Value == settings.Sort).Label;
        SortLabel.Text = settings.Sort == LibrarySort.Default ? ui[LabelKey.SettingsContinueWatchingSortModeTitle] : order;
        MarkTool(Sort, SortActive, settings.Sort != LibrarySort.Default);
        Label(Sort, $"{ui[LabelKey.SettingsSortTitles]} · {order}");
    }

    private static void MarkTool(Button button, FrameworkElement marker, bool active)
    {
        marker.Visibility = Show(active);
        if (active)
        {
            button.Background = Brush("SelectionTint");
            button.Foreground = Brush("PrimaryText");
        }
        else
        {
            button.ClearValue(BackgroundProperty);
            button.ClearValue(ForegroundProperty);
        }
    }

    private void SelectKind(object sender, RoutedEventArgs args) =>
        model.FilterLibrary(((Button)sender).Tag as string, model.LibraryGenre);

    private void PrepareKinds(object sender, object args)
    {
        var items = ((MenuFlyout)sender).Items;
        items.Clear();
        foreach (var tab in new[] { AllTitles, Movies, Series })
            items.Add(Choice((string)tab.Content, (string?)tab.Tag == model.LibraryKind,
                () => model.FilterLibrary((string?)tab.Tag, model.LibraryGenre)));
    }

    private void PrepareSort(object sender, object args)
    {
        var items = ((MenuFlyout)sender).Items;
        items.Clear();
        foreach (var (sort, label) in LibraryOptions.SortChoices)
            items.Add(Choice(label, sort == model.Settings.Current.Sort,
                async () => await SaveAsync(sort, model.Settings.Current.Filter)));
    }

    private void PrepareFilters(object sender, object args)
    {
        var items = ((MenuFlyout)sender).Items;
        items.Clear();
        foreach (var (filter, label) in LibraryOptions.FilterChoices)
            items.Add(Choice(label, filter == model.Settings.Current.Filter,
                async () => await SaveAsync(model.Settings.Current.Sort, filter)));

        if (model.LibraryGenres.Count == 0) return;
        items.Add(new MenuFlyoutSeparator());
        var genreMenu = new MenuFlyoutSubItem { Text = UiStrings.Current[LabelKey.LibraryFilterGenre] };
        genreMenu.Items.Add(Choice(UiStrings.Current[LabelKey.DiscoverAllGenres], model.LibraryGenre == null,
            () => model.FilterLibrary(model.LibraryKind, null)));
        foreach (var genre in model.LibraryGenres)
            genreMenu.Items.Add(Choice(genre, genre == model.LibraryGenre,
                () => model.FilterLibrary(model.LibraryKind, genre)));
        items.Add(genreMenu);
    }

    private static MenuFlyoutItemBase Choice(string text, bool selected, Action choose)
    {
        var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = selected };
        item.Click += (_, _) => choose();
        return item;
    }

    internal async Task<bool> SaveAsync(LibrarySort sort, LibraryFilter filter)
    {
        if (saving || model.Lifetime.IsCancellationRequested) return false;
        saving = true;
        Sort.IsEnabled = Filter.IsEnabled = false;
        try
        {
            await model.SaveLibraryPreferencesAsync(sort, filter);
            return !model.Lifetime.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (model.Lifetime.IsCancellationRequested) { return false; }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            model.Error = UiStrings.Current[LabelKey.SettingsSaveFailed];
            return false;
        }
        finally
        {
            saving = false;
            Sort.IsEnabled = Filter.IsEnabled = true;
        }
    }

    private void ChangeView(object sender, RoutedEventArgs args)
    {
        if (ListView == ReferenceEquals(sender, ListMode)) return;
        ListView = !ListView;
        UpdateMode();
        ViewChanged?.Invoke();
    }

    private void UpdateMode()
    {
        (ListView ? GridMode : ListMode).ClearValue(BackgroundProperty);
        (ListView ? ListMode : GridMode).Background = Brush("Selection");
        GridMode.Foreground = Brush(ListView ? "SecondaryText" : "SelectionForeground");
        ListMode.Foreground = Brush(ListView ? "SelectionForeground" : "SecondaryText");
        Label(GridMode, UiStrings.Current[LabelKey.WindowsGridView], !ListView);
        Label(ListMode, UiStrings.Current[LabelKey.WindowsListView], ListView);
    }

    private static void Label(Button button, string label, bool selected = false)
    {
        if (button is ChoiceButton choice) choice.SetSelection(selected, label);
        else AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
    }

    private static Brush Brush(string key) => (Brush)Microsoft.UI.Xaml.Application.Current.Resources[key];
    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
}
