using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Nuvio.Application.Details;
using Nuvio.Application.Localization;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    private readonly DetailService? service;
    private ProfileSettings preferences;
    private CancellationTokenSource? load, seasonLoad;
    private TitleDetails? titleDetails;
    private int? displayedSeason;
    private EpisodeItem[] displayedRows = [];
    private ChoiceButton? selectedSeason;
    private bool updating;

    public event Action? SearchContextChanged;
    public string SearchText { get; private set; } = "";
    public string SearchPlaceholder => selectedSeason == null ? "" :
        ITitleBarSearch.Placeholder($"{UiStrings.Current[LabelKey.ComposePlayerEpisodes]} · {selectedSeason.Label}");

    public void Search(string text)
    {
        SearchText = text;
        FilterEpisodes();
        if (IsLoaded && !string.IsNullOrWhiteSpace(text))
            SectionHeader.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
    }

    public void SubmitSearch()
    {
        if (Cards.ItemsSource is not EpisodeItem[] matches) return;
        var index = Array.FindIndex(matches, item => item.Released);
        if (index < 0 || Cards.GetOrCreateElement(index) is not Grid card) return;
        card.StartBringIntoView();
        if (card.FindName("EpisodePlay") is Button play) play.Focus(FocusState.Keyboard);
    }

    private void FilterEpisodes()
    {
        // Match only the visible episode number and title. Hidden spoilers must stay hidden.
        var term = SearchText.Trim();
        var matches = term.Length == 0 ? displayedRows : displayedRows
            .Where(row => row.PlayLabel.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        Cards.ItemsSource = matches;
        Cards.Visibility = Show(matches.Length > 0);
        NoMatchingEpisodes.Text = ITitleBarSearch.NoResults;
        NoMatchingEpisodes.Visibility = Show(matches.Length == 0 && term.Length != 0);
    }

    public event Action<Episode>? EpisodeRequested;
    public event Action<Episode, bool>? EpisodeWatchedRequested;
    internal TitleDetails? LoadedTitle => titleDetails;
    internal event Action? MetadataChanged;
    internal int? TmdbId => titleDetails?.TmdbId;

    private bool CanReadDetails => !_local && service != null && Entry.Title.CatalogType() != null;
    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void StopLoading()
    {
        creditSource = null;
        seasonLoad?.Cancel();
        seasonLoad?.Dispose();
        seasonLoad = null;
        load?.Cancel();
        load?.Dispose();
        load = null;
    }

    private async void TryAgain(object sender, RoutedEventArgs args) => await LoadDetailsAsync(true);

    private void SetDetailsBusy(bool busy)
    {
        RetryDetails.IsEnabled = !busy;
        BusyRing.IsActive = busy;
        BusyRing.Visibility = Show(busy);
    }

    private async Task LoadDetailsAsync(bool refresh)
    {
        if (!CanReadDetails || service == null) return;
        StopLoading();
        load = new();
        var ct = load.Token;
        bool series = Entry.Title.CatalogType() == "series";
        Supplement.Visibility = Visibility.Visible;
        Section.Text = series ? UiStrings.Current[LabelKey.ComposePlayerEpisodes] : UiStrings.Current[LabelKey.WindowsMoreInformation];
        SetDetailsBusy(true);
        var earlyScore = FillCriticsAsync(null, ct);
        Task extras = Task.CompletedTask;
        try
        {
            var result = refresh
                ? await service.LoadAsync(Entry.Title, refresh: true, ct)
                : await service.LoadForDisplayAsync(Entry.Title, ct);
            if (ct.IsCancellationRequested) return;
            var data = result.Data;
            int? preferred = CurrentSeason ?? Entry.NextEpisode?.Season ?? Entry.Progress?.Session.SeasonNumber;
            updating = true;
            titleDetails = data;
            MetadataChanged?.Invoke();
            UpdateTrailer();
            ApplyTitle(data.Title);
            ShowRating(Tmdb, data.Localized);
            Attribution.Visibility = Show(data.Localized);
            TmdbScore.Text = data.TmdbRating?.ToString("0.0") ?? "";
            var people = ShowCredits(data, series);
            extras = Task.WhenAll(FillCreditsAsync(result, people, ct), FillRatingAsync(result, ct),
                earlyScore, FillCriticsAsync(result, ct));
            RetryDetails.Visibility = Show(result.Offline || result.TranslationFailed);
            Status.Text = result.Offline ? result.FetchedAt.HasValue
                ? "Showing saved details." : "Details unavailable. Check your provider."
                : result.SaveFailed ? "Could not save these details for offline use."
                : result.TranslationFailed ? "Translation unavailable. Showing provider details."
                : series && data.Episodes.Length == 0 ? "No episodes available from your providers." : "";
            Status.Visibility = Show(Status.Text.Length > 0);
            ShowSeasons(data, preferred);
            Supplement.Visibility = Show(series || Status.Visibility == Visibility.Visible ||
                CreditSection.Visibility == Visibility.Visible || Attribution.Visibility == Visibility.Visible);
            SearchContextChanged?.Invoke();
            updating = false;
            await SelectSeasonAsync(refresh);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            if (!ct.IsCancellationRequested) SetDetailsBusy(false);
        }
        await extras;
    }

    private async Task FillCriticsAsync(DetailResult? result, CancellationToken ct)
    {
        try
        {
            var score = result == null
                ? await service!.PreviewTomatometerAsync(Entry.Title, ct)
                : await service!.TomatometerAsync(result, ct);
            if (!ct.IsCancellationRequested && (result != null || score != null)) CriticScore.Score = score;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private async Task FillRatingAsync(DetailResult result, CancellationToken ct)
    {
        if (service == null || Rating.Visibility == Visibility.Visible) return;
        try
        {
            var score = await service.MissingRatingAsync(result, ct);
            if (score is > 0 and <= 10 && !ct.IsCancellationRequested && Rating.Visibility == Visibility.Collapsed)
                ShowImdbRating(score.Value);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private int? CurrentSeason => selectedSeason?.Tag as int?;

    private void ShowSeasons(TitleDetails data, int? preferred)
    {
        var seasons = data.Episodes.Select(row => row.Video.Season).Distinct().OrderBy(n => n == 0).ThenBy(n => n).ToArray();
        Seasons.Visibility = Episodes.Visibility = Show(seasons.Length > 0);
        Reveal.Visibility = Show(preferences.BlurNextUp);
        selectedSeason = null;
        Seasons.Children.Clear();
        if (seasons.Length == 0)
        {
            SearchText = "";
            return;
        }

        var current = preferred is int number && seasons.Contains(number) ? number : seasons[0];
        foreach (var season in seasons)
        {
            var label = season == 0 ? UiStrings.Current[LabelKey.EpisodesSpecials]
                : UiStrings.Current.Format(LabelKey.EpisodesSeason, season);
            var pill = new ChoiceButton { Tag = season };
            AutomationProperties.SetAutomationId(pill, $"DetailsSeason-{season}");
            pill.SetFilterPill(season == current, label);
            if (season == current) selectedSeason = pill;
            pill.Click += SeasonChanged;
            Seasons.Children.Add(pill);
        }
        SizeEpisodes(ActualWidth - Supplement.Padding.Left - Supplement.Padding.Right);
    }

    private async void SeasonChanged(object sender, RoutedEventArgs args)
    {
        if (updating || sender is not ChoiceButton pill || pill == selectedSeason) return;
        selectedSeason?.SetFilterPill(false, selectedSeason.Label);
        selectedSeason = pill;
        pill.SetFilterPill(true, pill.Label);
        SearchContextChanged?.Invoke();
        await SelectSeasonAsync(false);
    }

    private async Task SelectSeasonAsync(bool refresh)
    {
        if (load == null || service == null || titleDetails == null || CurrentSeason is not { } season) return;
        seasonLoad?.Cancel();
        seasonLoad?.Dispose();
        seasonLoad = CancellationTokenSource.CreateLinkedTokenSource(load.Token);
        var ct = seasonLoad.Token;
        PopulateEpisodes();
        try
        {
            var localized = await service.SeasonAsync(titleDetails, season, refresh, ct);
            if (ct.IsCancellationRequested || ReferenceEquals(titleDetails, localized)) return;
            titleDetails = localized;
            PopulateEpisodes();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private void PopulateEpisodes()
    {
        if (updating || service == null || titleDetails == null || CurrentSeason is not { } season) return;
        var now = service.Now;
        var cards = titleDetails.Episodes.Where(row => row.Video.Season == season)
            .Select(row => EpisodeCard.Create(Entry, row, preferences, now, Reveal.IsChecked == true)).ToArray();
        ShowSeason(season, cards);
    }

    private void ShowSeason(int season, EpisodeCard[] cards)
    {
        var old = displayedRows;
        // Keep the page position and keyboard focus during spoiler, progress and translation updates.
        if (displayedSeason == season &&
            old.Select(item => item.Card.Video.Number).SequenceEqual(cards.Select(card => card.Video.Number)))
        {
            for (var i = 0; i < cards.Length; i++) old[i].Update(cards[i]);
            if (!string.IsNullOrWhiteSpace(SearchText)) FilterEpisodes();
            return;
        }

        displayedRows = cards.Select(card => new EpisodeItem(card, EpisodeSummaryLines)).ToArray();
        FilterEpisodes();
        if (IsLoaded && displayedSeason.HasValue && displayedSeason != season) DesktopMotion.Reveal(Cards);
        displayedSeason = season;
    }

    private void RevealSpoilers(object sender, RoutedEventArgs args) => PopulateEpisodes();

    private void ChooseEpisode(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: EpisodeItem { Released: true } item }) EpisodeRequested?.Invoke(item.Card.Video);
    }

    private void WatchEpisode(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: EpisodeItem { Released: true } item })
            EpisodeWatchedRequested?.Invoke(item.Card.Video, !item.Card.Watched);
    }
}

public sealed class EpisodeItem(EpisodeCard card, int summaryLines) : ObservableObject
{
    public EpisodeCard Card { get; private set; } = card;
    public int SummaryLines { get => summaryLines; internal set => SetProperty(ref summaryLines, value); }

    public void Update(EpisodeCard value)
    {
        if (value == Card) return;
        Card = value;
        OnPropertyChanged(string.Empty);
    }

    public override string ToString() => PlayLabel;
    public string AutomationId => $"DetailsEpisode-{Card.Video.Season}-{Card.Video.Number}";
    public string MarkId => $"MarkEpisode-{Card.Video.Season}-{Card.Video.Number}";
    public string Number => UiStrings.Current.Format(LabelKey.ComposePlayerEpisodeCodeFull, Card.Video.Season, Card.Video.Number);
    public string Title => Card.Obscured ? $"{UiStrings.Current[LabelKey.StreamsEpisodeFallbackTitle]} {Card.Video.Number}" : Card.Video.Title;
    public string? Summary => Card.Synopsis;
    public bool Obscured => Card.Obscured;
    public string? Thumbnail => Card.Video.Thumbnail;
    public bool Released => !Card.Upcoming;
    public double Progress => Card.Progress;
    public Visibility ProgressVisible => Progress > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MarkVisible => Released ? Visibility.Visible : Visibility.Collapsed;
    public string PlayLabel => $"{Number}  {Title}";
    public string MarkLabel => $"{UiStrings.Current[Card.Watched ? LabelKey.EpisodeMarkUnwatched : LabelKey.EpisodeMarkWatched]} · {Number}";
    public ControlTemplate MarkSymbol => MediaSymbols.Watch(Card.Watched);
    public Visibility SubtitleVisible => Subtitle.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public string Subtitle => string.Join("   ", new[]
    {
        Card.Upcoming ? UiStrings.Current[LabelKey.UpcomingSectionTitle] : Card.Watched ? UiStrings.Current[LabelKey.EpisodesCdWatched] : null,
        Card.Video.Released?.ToLocalTime().ToString("d MMM yyyy"),
        Card.Rating is { } score ? $"★ {score:0.0}" : null
    }.OfType<string>());
}
