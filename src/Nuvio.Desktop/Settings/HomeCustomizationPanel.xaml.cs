using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Home;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Settings;

public sealed partial class HomeCustomizationPanel : UserControl
{
    private sealed class Choice(string id, string label, bool shown, bool required = false)
    {
        public string Id => id;
        public string Label => label;
        public bool Shown { get; set; } = shown;
        public Visibility Optional => required ? Visibility.Collapsed : Visibility.Visible;
        public Visibility Required => required ? Visibility.Visible : Visibility.Collapsed;
        public string Up => $"Move {label} up";
        public string Down => $"Move {label} down";
    }

    private readonly ObservableCollection<Choice> rows = [], tabs = [];
    private readonly Dictionary<string, ComboBox> shortcutPickers = [];
    private HomeRow[] available = [], extras = [];
    private bool partyAvailable, updating;
    private HomeCustomization draft = new();
    public event Action? Changed;

    public HomeCustomizationPanel()
    {
        InitializeComponent();
        Rows.ItemsSource = rows;
        Tabs.ItemsSource = tabs;
        HeightMode.ItemsSource = new[] { "Follow Home layout", "Hidden", "Custom", "Full screen" };
        Titles.ItemsSource = new[] { "Original logo when available", "Plain text" };
        Trailers.ItemsSource = new[] { "On hover", "Disabled", "Automatic" };
        Startup.ItemsSource = new[] { "Home", "Discover", "Library", "Last opened tab on this PC" };
        TabStyle.ItemsSource = new[] { "Automatic", "Icons only", "Text only", "Icons and text" };
        foreach (var picker in new[] { HeightMode, Source, Titles, Trailers, Startup, TabStyle })
            picker.SelectionChanged += (_, _) => Update();
        foreach (var check in new[] { Ratings, Year, Runtime, Genres, Synopsis, Expand })
            check.Click += (_, _) => Update();
        BannerSize.ValueChanged += (_, _) => Update();
        Delay.ValueChanged += (_, _) => Update();
        Genre.SelectionChanged += (_, _) => Pin.IsEnabled = Genre.SelectedItem != null;
        BuildShortcuts();
        Value = draft;
    }

    internal void Configure(HomeViewModel model, bool hasParty)
    {
        available = model.RowOptions().ToArray();
        extras = model.ExtraRowOptions().ToArray();
        partyAvailable = hasParty;
        Value = draft;
    }

    public HomeCustomization Value
    {
        get => draft;
        set
        {
            updating = true;
            draft = value;
            var sources = new List<HomeRow> { new("automatic", "Automatic"),
                new("trending", "Trending and popular add-on catalogues"), new("library", "My library") };
            sources.AddRange(available.Where(row => row.Source is CatalogShelf || row.Id.StartsWith("folder-", StringComparison.Ordinal)));
            if (!sources.Any(row => row.Id == value.BannerSource))
                sources.Add(new(value.BannerSource, "Unavailable source"));
            Source.ItemsSource = sources;
            Source.SelectedIndex = sources.FindIndex(row => row.Id == value.BannerSource);
            HeightMode.SelectedIndex = value.BannerHeight switch { -1 => 0, 0 => 1, 100 => 3, _ => 2 };
            BannerSize.Value = value.BannerHeight > 0 ? value.BannerHeight : 50;
            Titles.SelectedIndex = value.UseLogos ? 0 : 1;
            Ratings.IsChecked = value.ShowRatings;
            Year.IsChecked = value.ShowYear;
            Runtime.IsChecked = value.ShowRuntime;
            Genres.IsChecked = value.ShowGenres;
            Synopsis.IsChecked = value.ShowSynopsis;
            Trailers.SelectedIndex = (int)value.Previews;
            Delay.Value = value.PreviewDelayMs;
            Startup.SelectedIndex = (int)value.StartupPage;
            TabStyle.SelectedIndex = (int)value.NavigationStyle;
            Expand.IsChecked = value.ExpandSidebar;
            ResetRows();
            ResetTabs();
            RefreshShortcuts();
            Refresh();
            updating = false;
        }
    }

    private void ResetRows()
    {
        rows.Clear();
        var order = draft.Rows.Split(',').ToHashSet();
        var pinned = extras.Where(row => row.Id is "downloads" or "unwatched" || order.Contains(row.Id) || order.Contains("-" + row.Id));
        foreach (var row in draft.Arrange(available.Concat(pinned), row => row.Id, includeHidden: true))
        {
            var optional = row.Id is "downloads" or "unwatched" || row.Id.StartsWith("genre-", StringComparison.Ordinal);
            rows.Add(new(row.Id, row.Heading, optional ? order.Contains(row.Id) : !order.Contains("-" + row.Id)));
        }
        UpdateGenres();
    }

    private void BuildShortcuts()
    {
        string[] options = ["Off", .. HomeCustomization.ShortcutLetters.Select(letter => $"Ctrl + {letter}")];
        foreach (var name in HomeCustomization.ShortcutCommands)
        {
            var picker = new ComboBox
            {
                Header = name, ItemsSource = options, HorizontalAlignment = HorizontalAlignment.Stretch,
                Style = DesignMetrics.Style("DialogChoice")
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(picker, name + "Shortcut");
            picker.SelectionChanged += (_, _) =>
            {
                if (updating || picker.SelectedIndex < 0) return;
                draft = draft.AssignShortcut(name, picker.SelectedIndex == 0 ? null :
                    HomeCustomization.ShortcutLetters[picker.SelectedIndex - 1]);
                updating = true;
                RefreshShortcuts();
                updating = false;
                Changed?.Invoke();
            };
            shortcutPickers.Add(name, picker);
            Keys.Children.Add(picker);
        }
    }

    private void RefreshShortcuts()
    {
        draft.TryGetShortcuts(out var bindings);
        foreach (var (name, picker) in shortcutPickers)
            picker.SelectedIndex = HomeCustomization.ShortcutLetters.IndexOf(bindings.GetValueOrDefault(name)) + 1;
    }

    private void UpdateGenres()
    {
        var known = rows.Select(row => row.Id).ToHashSet();
        var choices = extras.Where(row => row.Id.StartsWith("genre-", StringComparison.Ordinal) && !known.Contains(row.Id)).ToArray();
        Genre.ItemsSource = choices;
        Genre.SelectedIndex = -1;
        Pin.IsEnabled = false;
        GenreActions.Visibility = choices.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PinGenre(object sender, RoutedEventArgs args)
    {
        if (Genre.SelectedItem is not HomeRow row) return;
        var choice = new Choice(row.Id, row.Heading, true);
        rows.Add(choice);
        UpdateGenres();
        SaveOrder(rows);
        Rows.ScrollIntoView(choice);
    }

    private void ResetTabs()
    {
        tabs.Clear();
        var labels = new Dictionary<string, LabelKey>
        {
            ["Home"] = LabelKey.ComposeNavHome, ["Discover"] = LabelKey.ComposeSearchDiscoverTitle,
            ["Library"] = LabelKey.ComposeNavLibrary, ["Downloads"] = LabelKey.ComposeSettingsRootDownloadsTitle,
            ["Calendar"] = LabelKey.CalendarTitle, ["Collections"] = LabelKey.CollectionsHeader, ["Party"] = LabelKey.PartyTitle
        };
        var selected = draft.Navigation.Split(',');
        foreach (var id in selected.Concat(labels.Keys).Distinct())
        {
            if (id == "Party" && !partyAvailable && !selected.Contains(id)) continue;
            tabs.Add(new(id, UiStrings.Current[labels[id]], selected.Contains(id), id is "Home" or "Discover" or "Library"));
        }
    }

    private void ToggleRow(object sender, RoutedEventArgs args)
    {
        if (sender is not CheckBox { DataContext: Choice row } check) return;
        row.Shown = check.IsChecked == true;
        SaveOrder(tabs.Contains(row) ? tabs : rows);
    }

    private void MoveRow(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: Choice row } button) return;
        var list = tabs.Contains(row) ? tabs : rows;
        var index = list.IndexOf(row);
        var target = index + (button.Tag is "up" ? -1 : 1);
        if (index < 0 || target < 0 || target >= list.Count) return;
        list.Move(index, target);
        SaveOrder(list);
        (list == tabs ? Tabs : Rows).ScrollIntoView(row);
    }

    private void OrderChanged(ListViewBase sender, DragItemsCompletedEventArgs args) =>
        SaveOrder(sender == Tabs ? tabs : rows);

    private void SaveOrder(ObservableCollection<Choice> list)
    {
        if (updating) return;
        if (list == tabs) draft = draft with { Navigation = string.Join(',', tabs.Where(row => row.Shown).Select(row => row.Id)) };
        else
        {
            var known = rows.Select(row => row.Id).ToHashSet();
            var order = rows.Select(row => row.Shown ? row.Id : "-" + row.Id).ToList();
            var previous = draft.Rows.Split(',', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < previous.Length; i++)
                if (!known.Contains(previous[i].TrimStart('-'))) order.Insert(Math.Min(i, order.Count), previous[i]);
            draft = draft with { Rows = string.Join(',', order) };
        }
        Changed?.Invoke();
    }

    private void Update()
    {
        if (updating) return;
        draft = draft with
        {
            BannerHeight = HeightMode.SelectedIndex switch { 0 => -1, 1 => 0, 3 => 100, _ => (int)BannerSize.Value },
            BannerSource = (Source.SelectedItem as HomeRow)?.Id ?? draft.BannerSource,
            UseLogos = Titles.SelectedIndex == 0,
            ShowRatings = Ratings.IsChecked == true, ShowYear = Year.IsChecked == true,
            ShowRuntime = Runtime.IsChecked == true, ShowGenres = Genres.IsChecked == true,
            ShowSynopsis = Synopsis.IsChecked == true,
            Previews = (TrailerPreview)Trailers.SelectedIndex, PreviewDelayMs = (int)Delay.Value,
            StartupPage = (StartupPage)Startup.SelectedIndex, NavigationStyle = (NavigationStyle)TabStyle.SelectedIndex,
            ExpandSidebar = Expand.IsChecked == true
        };
        Refresh();
        Changed?.Invoke();
    }

    private void Refresh()
    {
        SizeOptions.Visibility = HeightMode.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        SizeLabel.Text = $"Minimum height · {draft.BannerHeight}% of the window";
        BannerOptions.Visibility = draft.BannerHeight == 0 ? Visibility.Collapsed : Visibility.Visible;
        DelayOptions.Visibility = draft.Previews == TrailerPreview.Off ? Visibility.Collapsed : Visibility.Visible;
        DelayLabel.Text = $"Preview delay · {draft.PreviewDelayMs / 1000d:0.##} seconds";
    }
}
