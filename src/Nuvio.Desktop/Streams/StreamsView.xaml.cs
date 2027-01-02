using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Application.Streams;
using Nuvio.Desktop.Artwork;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Party;
using Nuvio.Domain.Playback;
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
    private readonly string[] _preferredAudio;
    private StreamChoice[] _choices = [];
    private CancellationTokenSource? _request;
    private Episode? _episode;
    private bool _resolved;
    private bool _logoShown;
    private bool _sharedProvider;
    private Episode? _previousEpisode;
    private IReadOnlyList<Episode>? _episodes;
    private bool _finished;
    private bool _closed;

    public event Action<StreamPlan, Episode?>? PlayRequested;
    public event Action<StreamOption, Episode?>? DownloadRequested;
    internal event Action? DownloadsRequested;
    private void ViewDownloads(object sender, RoutedEventArgs args) => DownloadsRequested?.Invoke();

    internal void NotifyDownload(string message, bool success) =>
        ShowNotice(message, success ? InfoBarSeverity.Success : InfoBarSeverity.Error, success);

    internal void NotifySourceFailed() =>
        ShowNotice(UiStrings.Current[LabelKey.WindowsStreamLoadFailed], InfoBarSeverity.Error);

    private void ShowNotice(string message, InfoBarSeverity severity, bool openDownloads = false)
    {
        DownloadNotice.Severity = severity;
        OpenDownloads.Visibility = VisibleWhen(openDownloads);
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
    internal PartyPreview? Invitation { get; private set; }
    internal PartyMedia? RoomEpisode { get; private set; }
    private PartyMedia? PartyTarget => RoomEpisode ?? Invitation?.Media;

    // A continuing seat already belongs to the room. A selection reattaches playback
    // to it, without another preview, membership request or personal resume lookup.
    internal void ReleaseRoomEpisode(bool ended = false)
    {
        if (RoomEpisode == null) return;
        RoomEpisode = null;
        UpdateHeading();
        if (ended) ShowNotice(UiStrings.Current[LabelKey.PartyRoomClosed], InfoBarSeverity.Warning);
    }

    // Only the selected player owns the invitation. Returning to this list must not join again.
    internal PartyPreview? TakeInvitation()
    {
        if (Invitation is not { } preview) return null;
        Invitation = null;
        UpdateHeading();
        return preview;
    }

    public StreamsView(LibraryEntry entry, StreamSources service, int? tmdb, Episode? selected = null,
        bool changedProvider = false, IReadOnlyList<string>? preferredAudio = null, PartyPreview? invitation = null,
        PartyMedia? roomEpisode = null)
    {
        _title = entry.Title;
        _preferredAudio = (preferredAudio ?? []).Select(ContentLanguage.Normalize).OfType<string>().Distinct().ToArray();
        _labels = new PlaybackLabels(entry);
        Invitation = invitation;
        RoomEpisode = roomEpisode;
        _episode = PartyTarget is { } media ? media.RequestedEpisode() : selected ?? _labels.ResumeEpisode;
        _resolved = PartyTarget == null && selected != null && !changedProvider;
        _service = service;
        _tmdb = tmdb;
        InitializeComponent();
        DesktopMotion.WatchEffects(this, StopRowTransitions);
        Title.Text = _title.Name;
        var type = UiStrings.Current[_labels.IsSeries ? LabelKey.MediaSeries : LabelKey.MediaMovie];
        Kind.Text = entry.Preview().ReleaseInfo?.Trim() is { Length: > 0 } year ? $"{type}  ·  {year}" : type;
        RevealOnce(Poster);
        Poster.SourcePath = _title.Poster ?? entry.CatalogPoster;
        PosterFrame.Visibility = VisibleWhen(Poster.SourcePath != null);
        RevealOnce(Backdrop);
        Backdrop.Landscape = new(_title.Background, _title.Poster, entry.CatalogBackdrop, entry.CatalogPoster);
        InitializeSort();
    }

    private static void RevealOnce(CoverImage image)
    {
        image.PictureChanged += Ready;
        void Ready(bool ready)
        {
            if (!ready) return;
            image.PictureChanged -= Ready;
            DesktopMotion.Reveal(image, DesktopMotion.Normal);
        }
    }

    private bool ChoosingEpisode => _labels.IsSeries && _episode == null;

    internal int? Accent { get; private set; }

    internal void SetArtworkAccent(int? accent)
    {
        Accent = accent;
        ArtworkLight.Background = ArtworkGlow.LightBrush(.76, .28, .78, .86, accent ?? 0x548879, 52);
    }

    internal void SetTitleLogo(ImageSource? logo)
    {
        var source = Poster.SourcePath == null ? logo : null;
        if (ReferenceEquals(TitleArtwork.Source, source)) return;
        TitleArtwork.Source = source;
        Title.Opacity = source == null ? 1 : 0;
        if (source != null && !_logoShown)
        {
            _logoShown = true;
            if (IsLoaded) DesktopMotion.Reveal(TitleArtwork);
        }
    }

    internal void UpdateEntry(LibraryEntry entry)
    {
        var previous = WatchIcon.Template;
        _labels = new PlaybackLabels(entry);
        UpdateHeading();
        if (IsLoaded && Mark.Visibility == Visibility.Visible && previous != WatchIcon.Template)
            DesktopMotion.Reveal(WatchIcon, startScale: .82f, fadeMillis: 100);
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
        Invitation = null;
        RoomEpisode = null;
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
        Seasons.Visibility = Visibility.Collapsed;
        _choices = _matches = [];
        _expanded = null;
        UpdateComparison();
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
                var episodes = await _service.EpisodesAsync(_title, request.Token,
                    required: PartyTarget != null ? _episode : null);
                if (request.IsCancellationRequested) return;
                _episodes = episodes;
                if (_episode != null)
                {
                    _previousEpisode = _episode;
                    var match = _episode.ResolveForResume(episodes);
                    _resolved = match != null;
                    _episode = match ?? (PartyTarget != null ? _previousEpisode : null);
                    UpdateHeading();
                }
            }
            if (PartyTarget != null && _labels.IsSeries && !_resolved)
            {
                _episodes = null;
                ShowStatus(UiStrings.Current[LabelKey.PartyEpisodeUnavailable]);
            }
            else if (ChoosingEpisode)
            {
                if (_episodes is { Count: > 0 }) ShowSeasons(_episodes);
                else ShowStatus(UiStrings.Current[LabelKey.StreamsNoEpisodes]);
            }
            else
            {
                var options = await _service.FindAsync(_title, _tmdb, _episode, request.Token, refresh);
                if (request.IsCancellationRequested) return;
                if (options.Count == 0) ShowStatus(UiStrings.Current[LabelKey.StreamsNoStreams]);
                else
                {
                    // A combined provider response can contain hundreds of release descriptions.
                    var rows = await Task.Run(() => options.Select(item => new StreamChoice(item)).ToArray(), request.Token);
                    if (request.IsCancellationRequested) return;
                    ShowChoices(rows);
                }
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
        if (!ChoosingEpisode || _episodes == null) Seasons.Visibility = Visibility.Collapsed;
        ChangeEpisode.Visibility = Mark.Visibility = VisibleWhen(_episode != null && PartyTarget == null);
        Subtitle.Visibility = VisibleWhen(_episode != null);
        if (_episode is { } episode)
        {
            bool watched = _labels.Watched(episode);
            var action = UiStrings.Current[watched ? LabelKey.EpisodeMarkUnwatched : LabelKey.EpisodeMarkWatched];
            AutomationProperties.SetName(Mark, action);
            ToolTipService.SetToolTip(Mark, action);
            WatchIcon.Template = MediaSymbols.Watch(watched);
            Subtitle.Text = UiStrings.Current.Format(LabelKey.ComposePlayerEpisodeCodeFull, episode.Season, episode.Number);
            if (!string.IsNullOrEmpty(episode.Title)) Subtitle.Text += $"  •  {episode.Title}";
        }
        Resume.Text = PartyTarget == null ? _labels.Status(_episode) :
            $"{UiStrings.Current[LabelKey.PartyTitle]}  ·  {UiStrings.Current[RoomEpisode != null ? LabelKey.PartyChooseEpisodeSource : LabelKey.PartyChooseSource]}";
        ResumeLine.Visibility = VisibleWhen(!ChoosingEpisode && Resume.Text.Length > 0);
        ResumeProgress.Value = PartyTarget == null ? _labels.Percent(_episode) : 0;
        LayoutHeader(ActualWidth, ActualHeight);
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

    private void EnterRow(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Touch) SetRowSurface((Grid)sender, true);
    }

    private void LeaveRow(object sender, PointerRoutedEventArgs args) => SetRowSurface((Grid)sender, false);
    private void ResetRow(object sender, RoutedEventArgs args) => SetRowSurface((Grid)sender, false, reset: true);

    private void SetRowSurface(Grid row, bool hover, bool reset = false)
    {
        if (reset || !DesktopMotion.EffectsEnabled) row.BackgroundTransition = null;
        else row.BackgroundTransition ??= new BrushTransition { Duration = TimeSpan.FromMilliseconds(DesktopMotion.Fast) };
        row.Background = (Brush)Resources[hover ? "RowHover" : "RowSurface"];
    }

    private void StopRowTransitions()
    {
        if (Choices.ItemsPanelRoot is not { } panel) return;
        foreach (var item in panel.Children.OfType<ListViewItem>())
            if (item.ContentTemplateRoot is Grid row) row.BackgroundTransition = null;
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
        else if (choice.Stream != null) ToggleDetails(choice);
    }

    private void PlayStream(object sender, RoutedEventArgs args)
    {
        if (!_closed && sender is Button { DataContext: StreamChoice { Stream: { } option } })
            PlayRequested?.Invoke(StreamPlan.Manual(option), _episode);
    }

    private void StartAutomatic(object sender, RoutedEventArgs args)
    {
        if (_closed) return;
        var options = _matches.Select(row => row.Stream).OfType<StreamOption>().ToArray();
        if (options.Length > 0) PlayRequested?.Invoke(StreamPlan.Automatic(options), _episode);
    }

    private void ChangeProvider(object sender, RoutedEventArgs args) =>
        ChangeProviderRequested?.Invoke(this, EventArgs.Empty);

    private void ChooseEpisode(object sender, RoutedEventArgs args) => GoBack();

    public void GoBack()
    {
        if (_closed) return;
        if (_episode != null && PartyTarget == null)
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

    private void Resize(object sender, SizeChangedEventArgs args) =>
        LayoutHeader(args.NewSize.Width, args.NewSize.Height);

    private void LayoutHeader(double width, double height)
    {
        var compact = width < 620;
        var low = height < 450;
        var stacked = compact && !low;
        var iconOnly = !stacked && width < 520;
        ContentArea.Margin = compact || low ? new Thickness(10, 8, 10, 10) : new Thickness(24, 18, 24, 20);
        Info.Margin = new Thickness(0, 0, 0, compact || low ? 10 : 18);
        PosterFrame.Visibility = VisibleWhen(Poster.SourcePath != null && !low);
        PosterFrame.Width = compact ? 56 : 68;
        PosterFrame.Height = compact ? 76 : 92;
        PosterFrame.Margin = new Thickness(0, 0, compact ? 10 : 16, 0);
        Kind.Visibility = VisibleWhen(!compact && !low);
        Title.FontSize = compact || low ? 19 : 28;
        TitleSlot.Height = TitleArtwork.MaxHeight = compact || low ? 30 : 40;
        ResumeProgress.Visibility = VisibleWhen(width >= 550 && ResumeProgress.Value > 0);
        ResumeProgress.Width = width >= 860 ? 96 : 58;

        Grid.SetRow(Actions, stacked ? 1 : 0);
        Grid.SetColumn(Actions, stacked ? 0 : 2);
        Grid.SetColumnSpan(Actions, stacked ? 3 : 1);
        Actions.ColumnDefinitions[2].Width = stacked ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        Actions.ColumnSpacing = _episode == null ? 0 : 8;
        // Reserve Autoplay's slot so filtering to zero results keeps the header stable.
        Actions.MinHeight = !ChoosingEpisode ? 42 : 0;
        Info.RowSpacing = stacked && !ChoosingEpisode ? 10 : 0;
        EpisodeLabel.Visibility = VisibleWhen(width >= 930 || stacked && width >= 490);
        var padding = EpisodeLabel.Visibility == Visibility.Visible ? 16 : 10;
        ChangeEpisode.Padding = new Thickness(padding, 0, padding, 0);
        AutoLabel.Visibility = VisibleWhen(!iconOnly);
        AutoPlay.Padding = iconOnly ? new Thickness(10, 0, 10, 0) : new Thickness(20, 0, 20, 0);
        AutoPlay.HorizontalAlignment = stacked ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        Toolbar.Padding = compact || low ? new Thickness(10, 5, 10, 5) : new Thickness(18, 10, 18, 10);
        Toolbar.ColumnSpacing = compact ? 3 : 8;
        Heading.FontSize = compact ? 17 : 20;
        LayoutProvider(width);
    }

    private void LayoutProvider(double width)
    {
        var compactName = width is >= 320 and < 410 && _sharedProvider;
        ProviderIcon.Visibility = VisibleWhen(!compactName);
        ProviderText.Visibility = VisibleWhen(compactName || width >= 410);
        ProviderText.MaxWidth = Math.Clamp(width - 360, 70, 220);
        Provider.Padding = width < 410 ? new Thickness(4, 0, 4, 0) : new Thickness(9, 0, 9, 0);
    }
}

internal sealed class SeasonChoice(int number)
{
    public int Number => number;
    public string Label => number == 0 ? UiStrings.Current[LabelKey.EpisodesSpecials] : UiStrings.Current.Format(LabelKey.EpisodesSeason, number);
}
