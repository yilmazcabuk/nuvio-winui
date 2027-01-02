using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Artwork;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

public sealed partial class LibraryToolbar : UserControl
{
    private HomeViewModel model = null!;
    private HomeView page = null!;
    private readonly DispatcherTimer previewDelay = new() { Interval = TimeSpan.FromMilliseconds(95) };
    private ToggleMenuFlyoutItem? previewItem;
    private MenuFlyout? openMenu;
    private bool saving;
    internal bool ListView { get; private set; }
    internal event Action? ViewChanged;

    public LibraryToolbar() => InitializeComponent();

    internal void Attach(HomeView owner, HomeViewModel source)
    {
        model = source;
        page = owner;
        previewDelay.Tick += ShowPreview;
        ConnectMenu(Kind, KindArrow);
        ConnectMenu(Filter, FilterArrow);
        ConnectMenu(Sort, SortArrow);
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
        FilterLabel.Visibility = SortLabel.Visibility = FilterArrow.Visibility = SortArrow.Visibility = Show(labels);
        UpdateSummaryVisibility();
        AllTitles.MaxWidth = Movies.MaxWidth = Series.MaxWidth = Math.Clamp((width - (labels ? 526 : 222)) / 3, 88, 132);

        static Thickness ActionPadding(bool text) => text ? new Thickness(16, 0, 16, 0) : new Thickness(10, 0, 10, 0);
    }

    internal void Refresh()
    {
        var ui = UiStrings.Current;
        PreviewCount(null);
        var selected = model.LibraryKind switch { "movie" => Movies, "series" => Series, _ => AllTitles };
        foreach (var tab in new[] { AllTitles, Movies, Series })
        {
            tab.SetFilterPill(tab == selected, (string)tab.Content);
            ToolTipService.SetToolTip(tab, tab.Content);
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
        if (settings.Sort != LibrarySort.Default) filters.Add(order);
        ActiveChoices.Text = string.Join(" · ", filters);
        ToolTipService.SetToolTip(ActiveChoices, ActiveChoices.Text);
        Label(ClearChoices, $"{ui[LabelKey.ActionClear]} · {ActiveChoices.Text}");
        UpdateSummaryVisibility();
    }

    private void UpdateSummaryVisibility() =>
        CompactSummary.Visibility = Show(FilterLabel.Visibility == Visibility.Collapsed && ActiveChoices.Text.Length > 0);

    private async void ResetChoices(object sender, RoutedEventArgs args)
    {
        var focus = ClearChoices.FocusState;
        if (!await SaveAsync(LibrarySort.Default, LibraryFilter.All)) return;
        model.FilterLibrary(model.LibraryKind, null);
        if (focus == FocusState.Keyboard) Filter.Focus(FocusState.Keyboard);
    }

    internal void PreviewCount(int? count) =>
        Count.Text = UiStrings.Current.Count(CountKey.DownloadsTitles, count ?? model.Results.Count);

    private void ConnectMenu(Button trigger, FontIcon arrow)
    {
        var menu = (MenuFlyout)trigger.Flyout;
        menu.Opening += (_, _) =>
        {
            openMenu = menu;
            arrow.Glyph = "\uE70E";
            trigger.Background = Brush("SelectionTint");
            trigger.BorderBrush = trigger.Foreground = Brush("Accent");
        };
        menu.Closed += (_, _) =>
        {
            arrow.Glyph = "\uE70D";
            trigger.ClearValue(BorderBrushProperty);
            trigger.ClearValue(ForegroundProperty);
            trigger.ClearValue(BackgroundProperty);
            if (trigger == Sort) MarkTool(Sort, SortActive, model.Settings.Current.Sort != LibrarySort.Default);
            if (trigger == Filter) MarkTool(Filter, FilterActive, model.Settings.Current.Filter != LibraryFilter.All || model.LibraryGenre != null);
            if (openMenu == menu)
            {
                openMenu = null;
                ClearPreview();
            }
            menu.Items.Clear();
        };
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
            items.Add(Choice((string)tab.Content, model.CurrentLibrary with { Kind = (string?)tab.Tag },
                () => model.FilterLibrary((string?)tab.Tag, model.LibraryGenre)));
    }

    private void PrepareSort(object sender, object args)
    {
        var items = ((MenuFlyout)sender).Items;
        items.Clear();
        foreach (var (sort, label) in LibraryOptions.SortChoices)
            items.Add(Choice(label, model.CurrentLibrary with { Sort = sort },
                async () => await SaveAsync(sort, model.Settings.Current.Filter)));
    }

    private void PrepareFilters(object sender, object args)
    {
        var items = ((MenuFlyout)sender).Items;
        items.Clear();
        foreach (var (filter, label) in LibraryOptions.FilterChoices)
            items.Add(Choice(label, model.CurrentLibrary with { Filter = filter },
                async () => await SaveAsync(model.Settings.Current.Sort, filter)));

        if (model.LibraryGenres.Count == 0) return;
        items.Add(new MenuFlyoutSeparator { Style = DesignMetrics.Style("CompactMenuSeparator") });
        var genreMenu = new MenuFlyoutSubItem
        {
            Text = UiStrings.Current[LabelKey.LibraryFilterGenre],
            Icon = new SymbolIcon(Symbol.Video),
            Style = DesignMetrics.Style("CompactSubMenu")
        };
        genreMenu.Items.Add(Choice(UiStrings.Current[LabelKey.DiscoverAllGenres], model.CurrentLibrary with { Genre = null },
            () => model.FilterLibrary(model.LibraryKind, null)));
        foreach (var genre in model.LibraryGenres)
            genreMenu.Items.Add(Choice(genre, model.CurrentLibrary with { Genre = genre },
                () => model.FilterLibrary(model.LibraryKind, genre)));
        items.Add(genreMenu);
    }

    private ToggleMenuFlyoutItem Choice(string text, LibraryPreview choice, Action choose)
    {
        var posters = new Grid { Height = 40, HorizontalAlignment = HorizontalAlignment.Left };
        var item = new ToggleMenuFlyoutItem
        {
            Text = text, IsChecked = choice == model.CurrentLibrary, Style = (Style)Resources["PosterChoice"],
            Tag = posters
        };
        // Defer genre queries and decoding until the submenu actually opens. The shelf
        // and the stack use the same projection, including the Library search query.
        item.Loaded += (_, _) =>
        {
            if (item.DataContext is IEnumerable<LibraryEntry>) return;
            var entries = model.PreviewLibrary(choice);
            item.DataContext = entries;
            FillPosters(posters, entries);
        };
        item.PointerEntered += (_, e) =>
        {
            if (e.Pointer.PointerDeviceType != PointerDeviceType.Touch) QueuePreview(item);
        };
        item.GotFocus += (_, _) =>
        {
            if (item.FocusState == FocusState.Keyboard) QueuePreview(item);
        };
        item.PointerExited += (_, _) => LeaveChoice(item);
        item.LostFocus += (_, _) => LeaveChoice(item);
        item.Click += (_, _) =>
        {
            ClearPreview();
            choose();
        };
        return item;
    }

    private static void FillPosters(Grid stack, IEnumerable<LibraryEntry> entries)
    {
        foreach (var entry in entries.Take(3))
        {
            var card = new TitleCard(entry);
            var tile = new Grid
            {
                Width = 28, Height = 40, CornerRadius = new(5), Background = Brush("PosterSurface"),
                BorderBrush = Brush("ElevatedSurface"), BorderThickness = new(1),
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new(stack.Children.Count * 18, 0, 0, 0)
            };
            tile.Children.Add(new FontIcon { Glyph = "\uE714", FontSize = 13, Foreground = Brush("MutedText") });
            tile.Children.Add(new CoverImage { SourcePath = card.Cover, VideoPath = card.VideoPath, DecodeWidth = 64 });
            stack.Children.Insert(0, tile);
        }
        if (stack.Children.Count == 0)
            stack.Children.Add(new FontIcon { Glyph = "\uE721", FontSize = 18, Foreground = Brush("MutedText") });
    }

    private void QueuePreview(ToggleMenuFlyoutItem? item)
    {
        previewDelay.Stop();
        previewItem = item;
        previewDelay.Start();
    }

    private void ShowPreview(object? sender, object args)
    {
        previewDelay.Stop();
        if (openMenu is { IsOpen: true })
            page.PreviewLibrary(previewItem is { IsLoaded: true, DataContext: IEnumerable<LibraryEntry> entries } ? entries : null);
    }

    private void LeaveChoice(ToggleMenuFlyoutItem item)
    {
        // Crossing directly to the next row should not flash the committed shelf.
        if (previewItem == item) QueuePreview(null);
    }

    private void ClearPreview()
    {
        previewDelay.Stop();
        previewItem = null;
        page.PreviewLibrary(null);
    }

    internal async Task<bool> SaveAsync(LibrarySort sort, LibraryFilter filter)
    {
        if (saving || model.Lifetime.IsCancellationRequested) return false;
        saving = true;
        Sort.IsEnabled = Filter.IsEnabled = ClearChoices.IsEnabled = false;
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
            Sort.IsEnabled = Filter.IsEnabled = ClearChoices.IsEnabled = true;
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
        (ListView ? ListMode : GridMode).Background = Brush("Accent");
        GridMode.Foreground = Brush(ListView ? "PrimaryText" : "AccentForeground");
        ListMode.Foreground = Brush(ListView ? "AccentForeground" : "PrimaryText");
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
