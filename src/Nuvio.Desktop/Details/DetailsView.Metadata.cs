using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Details;
using Nuvio.Application.Localization;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    private readonly DetailService? service;
    private readonly ProfileSettings preferences;
    private CancellationTokenSource? load, seasonLoad;
    private TitleDetails? titleDetails;
    private int? displayedSeason;
    private EpisodeItem[] displayedRows = [];
    private int[] seasons = [];
    private bool updating;

    public event Action? SearchContextChanged;
    public string SearchText { get; private set; } = "";
    public string SearchPlaceholder => seasons.Length == 0 ? "" :
        ITitleBarSearch.Placeholder($"{UiStrings.Current[LabelKey.ComposePlayerEpisodes]} · {Seasons.SelectedItem}");

    public void Search(string text)
    {
        SearchText = text;
        FilterEpisodes();
        if (IsLoaded && !string.IsNullOrWhiteSpace(text))
            Episodes.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
    }

    public void SubmitSearch()
    {
        if (Cards.Items.Count > 0) Cards.Focus(FocusState.Keyboard);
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
        seasonLoad?.Cancel();
        seasonLoad?.Dispose();
        seasonLoad = null;
        load?.Cancel();
        load?.Dispose();
        load = null;
    }

    private async void RefreshTitle(object sender, RoutedEventArgs args) => await LoadDetailsAsync(true);

    private async Task LoadDetailsAsync(bool refresh)
    {
        if (!CanReadDetails || service == null) return;
        StopLoading();
        load = new();
        var ct = load.Token;
        bool series = Entry.Title.CatalogType() == "series";
        Supplement.Visibility = Visibility.Visible;
        Section.Text = series ? UiStrings.Current[LabelKey.ComposePlayerEpisodes] : UiStrings.Current[LabelKey.WindowsMoreInformation];
        BusyRing.IsActive = true;
        BusyRing.Visibility = Visibility.Visible;
        Refresh.IsEnabled = false;
        try
        {
            var result = await service.LoadAsync(Entry.Title, refresh, ct);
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
            Credits.Text = string.Join("\n", new[]
            {
                data.OriginalTitle != data.Title.Name ? data.OriginalTitle : null,
                data.Directors.Length == 0 ? null : UiStrings.Current[series ? LabelKey.PersonRoleCreator : LabelKey.DetailsDirector] + "    " + string.Join(", ", data.Directors),
                data.Cast.Length == 0 ? null : UiStrings.Current[LabelKey.SettingsMetaCast] + "    " + string.Join(", ", data.Cast.Take(12)),
                string.Join("    ", new[] { data.Country, data.Certification }.OfType<string>())
            }.Where(s => !string.IsNullOrWhiteSpace(s)));
            Credits.Visibility = Show(Credits.Text.Length > 0);
            Status.Text = result.Offline ? result.FetchedAt.HasValue
                ? "Showing saved details. Refresh to try again." : "Details unavailable. Check your provider or try again."
                : result.SaveFailed ? "Could not save these details for offline use."
                : result.TranslationFailed ? "Translation unavailable. Showing provider details."
                : series && data.Episodes.Length == 0 ? "No episodes available from your providers."
                : !series && Credits.Text.Length == 0 ? "No additional credits available." : "";
            Status.Visibility = Show(Status.Text.Length > 0);
            seasons = data.Episodes.Select(row => row.Video.Season).Distinct().OrderBy(n => n == 0).ThenBy(n => n).ToArray();
            Episodes.Visibility = Show(seasons.Length > 0);
            Reveal.Visibility = Show(preferences.BlurNextUp);
            Seasons.ItemsSource = seasons.Select(n => n == 0 ? UiStrings.Current[LabelKey.EpisodesSpecials] : UiStrings.Current.Format(LabelKey.EpisodesSeason, n)).ToArray();
            Seasons.SelectedIndex = seasons.Length == 0 ? -1 : Math.Max(0, Array.IndexOf(seasons, preferred ?? seasons[0]));
            if (seasons.Length == 0) SearchText = "";
            SearchContextChanged?.Invoke();
            updating = false;
            await SelectSeasonAsync(refresh);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                Refresh.IsEnabled = true;
                BusyRing.IsActive = false;
                BusyRing.Visibility = Visibility.Collapsed;
            }
        }
    }

    private int? CurrentSeason => Seasons.SelectedIndex is var index && index >= 0 && index < seasons.Length ? seasons[index] : null;

    private async void SeasonChanged(object sender, SelectionChangedEventArgs args)
    {
        if (updating) return;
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
        int? target = null;
        if (displayedSeason == season)
        {
            // Spoiler, progress and translation updates should not recreate the list or move focus.
            if (old.Select(item => item.Card.Video.Number).SequenceEqual(cards.Select(card => card.Video.Number)))
            {
                for (var i = 0; i < cards.Length; i++) old[i].Update(cards[i]);
                if (!string.IsNullOrWhiteSpace(SearchText)) FilterEpisodes();
                return;
            }
            if (Cards.ItemsPanelRoot is ItemsStackPanel panel && (uint)panel.FirstVisibleIndex < Cards.Items.Count)
                target = ((EpisodeItem)Cards.Items[panel.FirstVisibleIndex]).Card.Video.Number;
        }
        else target = PreferredEpisode(season);

        displayedRows = cards.Select(card => new EpisodeItem(card)).ToArray();
        FilterEpisodes();
        if (Cards.Items.Count != 0)
            Cards.ScrollIntoView(Cards.Items.OfType<EpisodeItem>().FirstOrDefault(row => row.Card.Video.Number == target) ?? Cards.Items[0],
                ScrollIntoViewAlignment.Leading);
        if (IsLoaded && displayedSeason.HasValue && displayedSeason != season) DesktopMotion.Reveal(Cards);
        displayedSeason = season;
    }

    private int? PreferredEpisode(int season) =>
        (Entry.NextEpisode?.Season ?? Entry.Progress?.Session.SeasonNumber) == season
            ? Entry.NextEpisode?.Number ?? Entry.Progress?.Session.EpisodeNumber : null;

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

    private async void Shuffle(object sender, RoutedEventArgs args)
    {
        if (load == null || service == null || titleDetails == null) return;
        var ct = load.Token;
        ShuffleButton.IsEnabled = false;
        try
        {
            var result = await service.ShuffleAsync(Entry, titleDetails, IncludeWatched.IsChecked == true, Guid.NewGuid(), ct);
            if (ct.IsCancellationRequested) return;
            ShuffleMessage.Text = result.Pick == null
                ? IncludeWatched.IsChecked == true ? UiStrings.Current[LabelKey.RandomEpisodeEmptySubtitle] : "No unwatched episodes. Try including watched episodes."
                : result.SaveFailed ? "Shuffle history could not be saved." : "";
            ShuffleMessage.Visibility = Show(ShuffleMessage.Text.Length > 0);
            if (result.Pick != null) EpisodeRequested?.Invoke(result.Pick);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { ShuffleButton.IsEnabled = true; }
    }
}

public sealed class EpisodeItem(EpisodeCard card) : ObservableObject
{
    public EpisodeCard Card { get; private set; } = card;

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
    public string MarkGlyph => Card.Watched ? "\uE930" : "\uECCA";
    public string Subtitle => string.Join("   ", new[]
    {
        Card.Upcoming ? UiStrings.Current[LabelKey.UpcomingSectionTitle] : Card.Watched ? UiStrings.Current[LabelKey.EpisodesCdWatched] : null,
        Card.Video.Released?.ToLocalTime().ToString("d MMM yyyy"),
        Card.Rating is { } score ? $"★ {score:0.0}" : null
    }.OfType<string>());
}
