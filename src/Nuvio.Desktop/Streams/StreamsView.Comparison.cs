using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Streams;

public sealed partial class StreamsView
{
    // Keep provider order for Autoplay. Sort only the list shown to the user.
    private StreamChoice[] _matches = [];
    private StreamChoice? _expanded;
    private readonly List<(LabelKey Key, bool Descending, ToggleMenuFlyoutItem Choice)> _sortChoices = [];
    private LabelKey _sort = LabelKey.StreamsLanguage;
    private bool _descending;
    private bool _compact;
    private bool Comparing => _choices.FirstOrDefault()?.Stream != null;

    private void ShowChoices(StreamChoice[] choices)
    {
        Choices.ItemsSource = null;
        _choices = choices;
        Choices.ItemTemplate = (DataTemplate)Resources[Comparing ? "StreamRow" : "EpisodeRow"];
        UpdateComparison();
        Filter();
        SearchContextChanged?.Invoke();
    }

    private void UpdateComparison()
    {
        var first = Comparing ? _choices[0].Metadata : null;
        var common = first is { Provider.Length: > 0 } &&
            _choices.All(row => row.Metadata.Provider == first.Provider && row.Metadata.Service == first.Service);
        ProviderText.Text = common ? first!.Provider : UiStrings.Current[LabelKey.StreamsChangeProvider];
        ServiceText.Text = common ? first!.Service : "";
        ServiceBadge.Visibility = VisibleWhen(ServiceText.Text.Length > 0);
        _sharedProvider = common;
        LayoutProvider(ActualWidth);
        if (Comparing)
        {
            foreach (var row in _choices)
            {
                row.ShowProvider = VisibleWhen(!common && row.Provider.Length > 0 && row.Source != row.Provider);
                row.IsCompact = _compact;
            }
        }
        CountBadge.Visibility = VisibleWhen(Comparing);
        UpdateColumns();
    }

    private void Filter()
    {
        var term = SearchText.Trim();
        var matches = term.Length == 0 ? _choices : _choices.Where(row => row.Matches(term)).ToArray();
        var entering = Choices.ItemsSource == null;
        // Typing another character should not flash the list or reset an unchanged viewport.
        if (!entering && _matches.SequenceEqual(matches)) return;
        _matches = matches;
        if (_expanded != null && !_matches.Contains(_expanded)) ToggleDetails(_expanded);
        AutoPlay.Visibility = VisibleWhen(Comparing && _matches.Length > 0);
        ResultCount.Text = _matches.Length.ToString("N0");
        if (_matches.Length == 0)
        {
            ShowStatus(ITitleBarSearch.NoResults, noMatches: true);
            return;
        }

        Spinner.IsActive = false;
        Status.Visibility = Visibility.Collapsed;
        Choices.Visibility = Visibility.Visible;
        if (Comparing) SortResults();
        else
        {
            Choices.ItemsSource = _matches;
            var previous = _matches.FirstOrDefault(item => item.Episode!.VideoId == _previousEpisode?.VideoId);
            Choices.ScrollIntoView(previous ?? _matches[0]);
        }
        if (entering) DesktopMotion.Reveal(Choices);
    }

    private void InitializeSort()
    {
        SortResolution.Tag = LabelKey.StreamsResolution;
        SortSource.Tag = LabelKey.StreamsSource;
        SortLanguage.Tag = LabelKey.StreamsLanguage;
        SortSize.Tag = LabelKey.StreamsSize;
        SortPeers.Tag = LabelKey.StreamsPeers;
        var menu = new MenuFlyout { MenuFlyoutPresenterStyle = DesignMetrics.Style("CompactMenu") };
        foreach (Button button in SortHeaders.Children)
        {
            var key = (LabelKey)button.Tag;
            var first = DefaultDescending(key);
            foreach (var descending in new[] { first, !first })
            {
                var item = new ToggleMenuFlyoutItem
                {
                    Style = DesignMetrics.Style("CompactMenuChoice"),
                    Icon = new FontIcon { Glyph = descending ? "\uE74B" : "\uE74A" },
                    Text = SortLabel(key, descending)
                };
                item.Click += (_, _) => SetSort(key, descending);
                _sortChoices.Add((key, descending, item));
                menu.Items.Add(item);
            }
        }
        CompactSort.Flyout = menu;
        menu.Opened += (_, _) =>
        {
            SortChevron.Glyph = "\uE70E";
            CompactSort.Background = (Brush)App.Current.Resources["SelectionTint"];
            CompactSort.Foreground = CompactSort.BorderBrush = (Brush)App.Current.Resources["Accent"];
        };
        menu.Closed += (_, _) =>
        {
            SortChevron.Glyph = "\uE70D";
            CompactSort.ClearValue(BackgroundProperty);
            CompactSort.ClearValue(ForegroundProperty);
            CompactSort.ClearValue(BorderBrushProperty);
        };
        UpdateColumns();
    }

    private static bool DefaultDescending(LabelKey key) => key != LabelKey.StreamsLanguage;

    private string SortLabel(LabelKey key, bool descending)
    {
        var direction = key switch
        {
            LabelKey.StreamsResolution => descending ? LabelKey.StreamsHighestResolution : LabelKey.StreamsLowestResolution,
            LabelKey.StreamsSource => descending ? LabelKey.StreamsHighestQuality : LabelKey.StreamsLowestQuality,
            LabelKey.StreamsSize => descending ? LabelKey.StreamsLargestFirst : LabelKey.StreamsSmallestFirst,
            LabelKey.StreamsPeers => descending ? LabelKey.StreamsMostPeers : LabelKey.StreamsFewestPeers,
            LabelKey.StreamsLanguage when _preferredAudio.Length > 0 =>
                descending ? LabelKey.StreamsPreferredLast : LabelKey.StreamsPreferredFirst,
            _ => descending ? LabelKey.StreamsDescending : LabelKey.StreamsAscending
        };
        return $"{UiStrings.Current[key]} · {UiStrings.Current[direction]}";
    }

    private void UpdateColumns()
    {
        SortHeaders.Visibility = VisibleWhen(Comparing && !_compact);
        CompactSorting.Visibility = CompactSort.Visibility = VisibleWhen(Comparing && _compact);
        var arrow = _descending ? " ↓" : " ↑";
        var labels = UiStrings.Current;
        foreach (Button button in SortHeaders.Children)
        {
            var key = (LabelKey)button.Tag;
            var selected = key == _sort;
            button.Content = labels[key] + (selected ? arrow : "");
            button.Foreground = (Brush)App.Current.Resources[selected ? "CinematicAccent" : "SecondaryText"];
            AutomationProperties.SetName(button, selected ? SortLabel(key, _descending) : labels[key]);
            ToolTipService.SetToolTip(button, SortLabel(key, selected ? !_descending : DefaultDescending(key)));
        }
        SortText.Text = labels[_sort] + arrow;
        foreach (var (key, descending, choice) in _sortChoices)
            choice.IsChecked = key == _sort && descending == _descending;
        AutomationProperties.SetName(CompactSort, $"{labels[LabelKey.StreamsSortBy]} {SortLabel(_sort, _descending)}");
    }

    private void SortColumn(object sender, RoutedEventArgs args)
    {
        var key = (LabelKey)((Button)sender).Tag;
        SetSort(key, key == _sort ? !_descending : DefaultDescending(key));
    }

    private void SetSort(LabelKey key, bool descending)
    {
        _sort = key;
        _descending = descending;
        UpdateColumns();
        if (Comparing && _matches.Length > 0) SortResults();
    }

    private void SortResults()
    {
        long? Key(StreamChoice row) => _sort switch
        {
            LabelKey.StreamsResolution => row.Metadata.Resolution,
            LabelKey.StreamsSource => row.Metadata.SourceQuality,
            LabelKey.StreamsSize => row.Metadata.SizeBytes,
            LabelKey.StreamsPeers => row.Metadata.Peers,
            _ => row.Metadata.AudioPriority(_preferredAudio)
        };

        // Nullable values already sort last in descending order. Keep them there when reversed.
        var sorted = _descending ? _matches.OrderByDescending(Key)
            : _matches.OrderBy(row => Key(row) == null).ThenBy(Key);
        if (_sort == LabelKey.StreamsLanguage)
        {
            var comparer = StringComparer.Create(CultureInfo.CurrentUICulture, ignoreCase: true);
            sorted = _descending ? sorted.ThenByDescending(row => row.Language, comparer)
                : sorted.ThenBy(row => row.Language, comparer);
        }

        // Break ties by playback quality, then availability. LINQ preserves provider order for equal rows.
        if (_sort != LabelKey.StreamsSource) sorted = sorted.ThenByDescending(row => row.Metadata.SourceQuality);
        if (_sort != LabelKey.StreamsResolution) sorted = sorted.ThenByDescending(row => row.Metadata.Resolution);
        if (_sort != LabelKey.StreamsPeers) sorted = sorted.ThenByDescending(row => row.Metadata.Peers);
        var ordered = sorted.ToArray();
        Choices.ItemsSource = ordered;
        Choices.ScrollIntoView(ordered[0]);
    }

    private void ResizeResults(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 740;
        if (compact == _compact) return;
        _compact = compact;
        if (!Comparing) return;
        foreach (var row in _choices) row.IsCompact = compact;
        UpdateColumns();
    }

    private void ToggleDetails(StreamChoice row)
    {
        if (_expanded != null) _expanded.Expanded = false;
        _expanded = _expanded == row ? null : row;
        if (_expanded == null) return;
        row.Expanded = true;
        // Let the expanded template measure before bringing a bottom-row release into view.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed && _expanded == row && Choices.Items.Contains(row)) Choices.ScrollIntoView(row);
        });
    }
}
