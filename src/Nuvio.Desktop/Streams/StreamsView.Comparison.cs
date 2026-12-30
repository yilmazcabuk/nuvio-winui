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
        _matches = term.Length == 0 ? _choices : _choices.Where(row => row.Matches(term)).ToArray();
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
        DesktopMotion.Reveal(Choices);
    }

    private void InitializeSort()
    {
        SortResolution.Tag = LabelKey.StreamsResolution;
        SortSource.Tag = LabelKey.StreamsSource;
        SortLanguage.Tag = LabelKey.StreamsLanguage;
        SortSize.Tag = LabelKey.StreamsSize;
        SortPeers.Tag = LabelKey.StreamsPeers;
        var menu = new MenuFlyout();
        foreach (Button button in SortHeaders.Children)
        {
            var key = (LabelKey)button.Tag;
            foreach (var descending in new[] { false, true })
            {
                var item = new MenuFlyoutItem { Text = SortLabel(key, descending) };
                item.Click += (_, _) => SetSort(key, descending);
                menu.Items.Add(item);
            }
        }
        CompactSort.Flyout = menu;
        UpdateColumns();
    }

    private static string SortLabel(LabelKey key, bool descending) =>
        $"{UiStrings.Current[key]} · {UiStrings.Current[descending ? LabelKey.StreamsDescending : LabelKey.StreamsAscending]}";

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
        }
        SortText.Text = labels[_sort] + arrow;
        AutomationProperties.SetName(CompactSort, $"{labels[LabelKey.StreamsSortBy]} {SortLabel(_sort, _descending)}");
    }

    private void SortColumn(object sender, RoutedEventArgs args)
    {
        var key = (LabelKey)((Button)sender).Tag;
        SetSort(key, key == _sort ? !_descending : key is LabelKey.StreamsSize or LabelKey.StreamsPeers or LabelKey.StreamsResolution);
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
        object? Key(StreamChoice row) => _sort switch
        {
            LabelKey.StreamsResolution => row.Metadata.Resolution,
            LabelKey.StreamsSource => row.Metadata.Source.Length == 0 ? null : row.Metadata.Source,
            LabelKey.StreamsSize => row.Metadata.SizeBytes,
            LabelKey.StreamsPeers => row.Metadata.Peers,
            _ => row.Metadata.Language.Length == 0 ? null : row.Language
        };

        // Sort numeric values in their original units. Unknowns follow known values in either direction.
        var knownFirst = _matches.OrderBy(row => Key(row) == null);
        var ordered = (_descending ? knownFirst.ThenByDescending(Key) : knownFirst.ThenBy(Key))
            .ThenByDescending(row => row.Metadata.Resolution)
            .ThenByDescending(row => row.Metadata.Peers)
            .ToArray();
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
