using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Downloads;
using Nuvio.Domain.Streams;
using global::Windows.System;
using global::Windows.UI.Core;

namespace Nuvio.Desktop.Streams;

public sealed partial class StreamsView : UserControl, IBackTarget, ITitleBarSearch
{
    private readonly LibraryTitle _title;
    private PlaybackLabels _labels;
    private readonly StreamSources _service;
    private readonly int? _tmdb;
    private StreamChoice[] _choices = [];
    private CancellationTokenSource? _request;
    private Episode? _episode;
    private bool _resolved;
    private Episode? _previousEpisode;
    private IReadOnlyList<Episode>? _episodes;
    private bool _finished;
    private bool _closed;

    public event Action<StreamPlan, Episode?>? PlayRequested;
    public event Action<StreamOption, Episode?>? DownloadRequested;
    internal event Action? DownloadsRequested;
    private void ViewDownloads(object sender, RoutedEventArgs args) => DownloadsRequested?.Invoke();

    internal void NotifyDownload(string message, bool success)
    {
        DownloadNotice.Severity = success ? InfoBarSeverity.Success : InfoBarSeverity.Error;
        OpenDownloads.Visibility = VisibleWhen(success);
        DownloadNotice.Title = message;
        DownloadNotice.IsOpen = true;
    }

    private void Download(object sender, RoutedEventArgs args)
    {
        if (!_closed && sender is Button { DataContext: StreamChoice { Stream: { } option, CanDownload: Visibility.Visible } })
            DownloadRequested?.Invoke(option, _episode);
    }
    public event Action<Episode, bool>? WatchedRequested;
    public event EventHandler? BackRequested;
    public event EventHandler? ChangeProviderRequested;
    public event Action? SearchContextChanged;
    public string SearchPlaceholder => _choices.Length == 0 ? "" : ITitleBarSearch.Placeholder(Heading.Text);
    public string SearchText { get; private set; } = "";

    public void Search(string text)
    {
        SearchText = text;
        if (_choices.Length > 0) Filter();
    }

    public void SubmitSearch()
    {
        if (Choices.Items.Count > 0) Choices.Focus(FocusState.Keyboard);
    }

    internal IReadOnlyList<Episode>? Episodes => _episodes;
    internal Episode? SelectedEpisode => _episode;
    public StreamsView(LibraryEntry entry, StreamSources service, int? tmdb, Episode? selected = null, bool changedProvider = false)
    {
        _title = entry.Title;
        _labels = new PlaybackLabels(entry);
        _episode = selected ?? _labels.ResumeEpisode;
        _resolved = selected != null && !changedProvider;
        _service = service;
        _tmdb = tmdb;
        InitializeComponent();
        Title.Text = _title.Name;
        Backdrop.PictureChanged += RevealBackdrop;
        Backdrop.Landscape = new(_title.Background, _title.Poster);
    }

    private void RevealBackdrop(bool ready)
    {
        if (!ready) return;
        Backdrop.PictureChanged -= RevealBackdrop;
        DesktopMotion.Reveal(Backdrop, DesktopMotion.Normal);
    }

    private bool ChoosingEpisode => _labels.IsSeries && _episode == null;

    internal void SetTitleLogo(ImageSource? logo)
    {
        TitleArtwork.Source = logo;
        Title.Opacity = logo == null ? 1 : 0;
    }

    internal void UpdateEntry(LibraryEntry entry)
    {
        var previous = WatchIcon.Glyph;
        _labels = new PlaybackLabels(entry);
        UpdateHeading();
        if (IsLoaded && previous != WatchIcon.Glyph) DesktopMotion.Reveal(WatchIcon);
    }

    private void ToggleWatched(object sender, RoutedEventArgs args)
    {
        if (!_closed && _episode is { } episode) WatchedRequested?.Invoke(episode, !_labels.Watched(episode));
    }

    private void ViewLoaded(object sender, RoutedEventArgs args)
    {
        if (_closed) return;
        // Reuse completed results and the list position when returning from the player.
        if (_finished) FocusResults();
        else LoadChoices();
    }

    private void ViewUnloaded(object sender, RoutedEventArgs args) => _request?.Cancel();

    public void Cancel()
    {
        _closed = true;
        _request?.Cancel();
    }

    private void RetryLoading(object sender, RoutedEventArgs args)
    {
        if (ChoosingEpisode) _episodes = null;
        LoadChoices(refresh: true);
    }

    private async void LoadChoices(bool refresh = false)
    {
        if (_closed || !IsLoaded) return;
        _request?.Cancel();
        using var request = new CancellationTokenSource();
        _request = request;
        _finished = false;
        _choices = [];
        if (!refresh) SearchText = "";
        SearchContextChanged?.Invoke();
        AutoPlay.Visibility = Visibility.Collapsed;
        Provider.Focus(FocusState.Programmatic);
        UpdateHeading();
        ShowStatus(UiStrings.Current[ChoosingEpisode ? LabelKey.RandomEpisodeLoading : LabelKey.StreamsFindingStreams], loading: true);
        try
        {
            if (_labels.IsSeries && _episodes == null && (!_resolved || _episode == null))
            {
                var episodes = await _service.EpisodesAsync(_title, request.Token);
                if (request.IsCancellationRequested) return;
                _episodes = episodes;
                if (_episode != null)
                {
                    _previousEpisode = _episode;
                    _episode = _episode.ResolveForResume(episodes);
                    _resolved = _episode != null;
                    UpdateHeading();
                }
            }
            if (ChoosingEpisode)
            {
                if (_episodes is { Count: > 0 }) ShowSeasons(_episodes);
                else ShowStatus("This provider has no episodes for this series.");
            }
            else
            {
                var options = await _service.FindAsync(_title, _tmdb, _episode, request.Token, refresh);
                if (request.IsCancellationRequested) return;
                if (options.Count == 0) ShowStatus("This provider has no playable streams for this title.");
                else ShowChoices(options.Select(item => new StreamChoice(item)).ToArray());
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return; }
        catch (StreamDiscoveryException error)
        {
            if (request.IsCancellationRequested) return;
            ShowStatus(error.Message);
        }
        finally
        {
            if (ReferenceEquals(request, _request)) _request = null;
        }

        _finished = true;
        Refresh.IsEnabled = true;
        if (ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), Provider)) FocusResults();
    }

    private void UpdateHeading()
    {
        Heading.Text = UiStrings.Current[ChoosingEpisode ? LabelKey.ComposePlayerEpisodes : LabelKey.ComposePlayerPanelStreams];
        AutomationProperties.SetName(Choices, Heading.Text);
        Seasons.Visibility = Visibility.Collapsed;
        ChangeEpisode.Visibility = Subtitle.Visibility = Mark.Visibility = VisibleWhen(_episode != null);
        if (_episode is { } episode)
        {
            bool watched = _labels.Watched(episode);
            var action = UiStrings.Current[watched ? LabelKey.EpisodeMarkUnwatched : LabelKey.EpisodeMarkWatched];
            AutomationProperties.SetName(Mark, action);
            ToolTipService.SetToolTip(Mark, action);
            WatchIcon.Glyph = watched ? "\uE930" : "\uECCA";
            Subtitle.Text = UiStrings.Current.Format(LabelKey.ComposePlayerEpisodeCodeFull, episode.Season, episode.Number);
            if (!string.IsNullOrEmpty(episode.Title)) Subtitle.Text += $"  •  {episode.Title}";
        }
        Resume.Text = _labels.Status(_episode);
        Resume.Visibility = VisibleWhen(!ChoosingEpisode && Resume.Text.Length > 0);
    }

    private static Visibility VisibleWhen(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void ShowStatus(string message, bool loading = false, bool noMatches = false)
    {
        var changed = Status.Visibility != Visibility.Visible || Spinner.IsActive != loading;
        Choices.Visibility = Visibility.Collapsed;
        Choices.ItemsSource = null;
        Status.Visibility = Visibility.Visible;
        Spinner.IsActive = loading;
        Spinner.Visibility = VisibleWhen(loading);
        Retry.Visibility = VisibleWhen(!loading && !noMatches);
        Refresh.IsEnabled = !loading;
        Message.Text = message;
        if (changed) DesktopMotion.Reveal(Status);
    }

    private void ShowSeasons(IReadOnlyList<Episode> episodes)
    {
        var seasons = episodes.Select(item => item.Season).Distinct().Select(n => new SeasonChoice(n)).ToArray();
        Seasons.Visibility = Visibility.Visible;
        Seasons.ItemsSource = seasons;
        Seasons.SelectedItem = seasons.FirstOrDefault(item => item.Number == _previousEpisode?.Season)
            ?? seasons.FirstOrDefault(item => item.Number == 1) ?? seasons[0];
    }

    private void SeasonChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_closed || !ChoosingEpisode || Seasons.SelectedItem is not SeasonChoice season || _episodes == null) return;
        var rows = _episodes.Where(item => item.Season == season.Number)
            .Select(item => new StreamChoice(item, _labels.Status(item))).ToArray();
        if (rows.Length > 0) ShowChoices(rows);
    }

    private void ShowChoices(StreamChoice[] choices)
    {
        _choices = choices;
        Filter();
        SearchContextChanged?.Invoke();
    }

    private void Filter()
    {
        var term = SearchText.Trim();
        var choices = term.Length == 0 ? _choices : _choices.Where(row =>
            row.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            row.Description.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        AutoPlay.Visibility = VisibleWhen(choices.FirstOrDefault()?.Stream != null);
        if (choices.Length == 0)
        {
            ShowStatus(ITitleBarSearch.NoResults, noMatches: true);
            return;
        }
        Spinner.IsActive = false;
        Status.Visibility = Visibility.Collapsed;
        Choices.Visibility = Visibility.Visible;
        Choices.ItemsSource = choices;
        var previous = choices.FirstOrDefault(item => item.Episode != null && item.Episode.VideoId == _previousEpisode?.VideoId);
        Choices.ScrollIntoView(previous ?? choices[0]);
        DesktopMotion.Reveal(Choices);
    }

    private void EnterRow(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Touch) SetRowSurface((Grid)sender, true);
    }

    private void LeaveRow(object sender, PointerRoutedEventArgs args) => SetRowSurface((Grid)sender, false);
    private void ResetRow(object sender, RoutedEventArgs args) => SetRowSurface((Grid)sender, false, reset: true);

    private void SetRowSurface(Grid row, bool hover, bool reset = false)
    {
        if (reset || !DesktopMotion.Enabled) row.BackgroundTransition = null;
        else row.BackgroundTransition ??= new BrushTransition { Duration = TimeSpan.FromMilliseconds(DesktopMotion.Fast) };
        row.Background = (Brush)Resources[hover ? "RowHover" : "RowSurface"];
    }

    private void FocusResults()
    {
        if (Choices.Visibility == Visibility.Visible) Choices.Focus(FocusState.Programmatic);
        else if (Retry.Visibility == Visibility.Visible) Retry.Focus(FocusState.Programmatic);
        else Provider.Focus(FocusState.Programmatic);
    }

    private void Activate(object sender, ItemClickEventArgs args)
    {
        if (_closed || args.ClickedItem is not StreamChoice choice) return;
        if (choice.Episode != null)
        {
            _episode = choice.Episode;
            LoadChoices();
        }
        else if (choice.Stream != null) PlayRequested?.Invoke(StreamPlan.Manual(choice.Stream), _episode);
    }

    private void StartAutomatic(object sender, RoutedEventArgs args)
    {
        if (_closed) return;
        var options = Choices.Items.OfType<StreamChoice>().Select(row => row.Stream).OfType<StreamOption>().ToArray();
        if (options.Length > 0) PlayRequested?.Invoke(StreamPlan.Automatic(options), _episode);
    }

    private void ChangeProvider(object sender, RoutedEventArgs args) =>
        ChangeProviderRequested?.Invoke(this, EventArgs.Empty);

    private void ChooseEpisode(object sender, RoutedEventArgs args) => GoBack();

    public void GoBack()
    {
        if (_closed) return;
        if (_episode != null)
        {
            _previousEpisode = _episode;
            _episode = null;
            LoadChoices();
            return;
        }
        Cancel();
        BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void NavigateBack(object sender, KeyRoutedEventArgs args)
    {
        if (Seasons.IsDropDownOpen) return;
        bool altLeft = args.Key == VirtualKey.Left &&
            InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(CoreVirtualKeyStates.Down);
        if (!altLeft && args.Key is not (VirtualKey.Back or VirtualKey.GoBack or VirtualKey.Escape or VirtualKey.GamepadB))
            return;
        args.Handled = true;
        if (!args.KeyStatus.WasKeyDown) GoBack();
    }

    private void HandleMouseButton(object sender, PointerRoutedEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsXButton1Pressed) return;
        args.Handled = true;
        GoBack();
    }

    private void Resize(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        bool narrow = width < 840;
        Grid.SetRow(Info, narrow ? 0 : 1);
        Grid.SetColumnSpan(Info, narrow ? 2 : 1);
        Info.Margin = narrow ? new Thickness(18, 8, 18, 8) : new Thickness(24, 0, 24, 0);
        Title.FontSize = DesignMetrics.Size(narrow ? "CompactPageHeadingSize" : "CatalogHeadingSize");
        Title.MaxLines = narrow ? 1 : 3;
        // Reserve the compact header so a late logo cannot move the list under the pointer.
        TitleArtwork.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        TitleArtwork.MaxHeight = narrow ? 44 : args.NewSize.Height < 460 ? 72 : 120;
        TitleSlot.MinHeight = narrow ? TitleArtwork.MaxHeight : 0;
        Subtitle.FontSize = narrow ? 14 : 19;
        Subtitle.MaxLines = narrow ? 1 : 2;
        Title.TextAlignment = Subtitle.TextAlignment = narrow ? TextAlignment.Left : TextAlignment.Center;
        Grid.SetColumn(Panel, narrow ? 0 : 1);
        Grid.SetColumnSpan(Panel, narrow ? 2 : 1);
        Panel.Margin = narrow ? new Thickness(12, 0, 12, 12) : new Thickness(0, 12, 12, 12);
        ProviderText.Visibility = VisibleWhen(width >= 460);
    }
}

internal sealed class SeasonChoice(int number)
{
    public int Number => number;
    public string Label => number == 0 ? UiStrings.Current[LabelKey.EpisodesSpecials] : UiStrings.Current.Format(LabelKey.EpisodesSeason, number);
}

internal sealed class StreamChoice
{
    public Episode? Episode { get; }
    public StreamOption? Stream { get; }
    public string Name { get; }
    public string Description { get; }
    public Visibility HasDescription => Description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility CanDownload { get; } = Visibility.Collapsed;
    public Visibility StreamingOnly { get; } = Visibility.Collapsed;
    public string Glyph => Episode != null ? "\uE76C" : "\uE768";

    public StreamChoice(Episode episode, string status)
    {
        Episode = episode;
        Name = $"{UiStrings.Current[LabelKey.StreamsEpisodeFallbackTitle]} {episode.Number}";
        Description = episode.Title == Name ? "" : episode.Title;
        if (status.Length > 0) Description = Description.Length == 0 ? status : $"{status}  •  {Description}";
    }

    public StreamChoice(StreamOption stream)
    {
        Stream = stream;
        if (DirectDownload.SupportsStream(stream.Url)) CanDownload = Visibility.Visible;
        else StreamingOnly = Visibility.Visible;
        Name = stream.Name;
        Description = stream.Description;
    }

    public override string ToString() => Name;
}
