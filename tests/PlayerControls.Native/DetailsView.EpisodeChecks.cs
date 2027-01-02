using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Details;
using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    private static async Task CheckEpisodesAsync(Window window, DetailService service, IMetadataStore store, Action<bool, string> check)
    {
        var title = new LibraryTitle("tt1122335", "series", "Series")
        {
            // At 150% scale these facts sum to a fraction more than their rounded column width.
            ReleaseInfo = "2025", Runtime = "43", ImdbRating = 7.0f, Genres = ["Documentary", "Crime"],
            Description = "A short series synopsis."
        };
        var episodes = Enumerable.Range(0, 8).SelectMany(season => Enumerable.Range(1, 10).Select(i =>
            new EpisodeDetails(new($"s{season}e{i}", season, i, $"Title {i}"), "Line one\nLine two\nLine three"))).ToArray();
        await store.WriteAsync(new([], "series", title.ContentId, ""), "title",
            new DetailResult(new(title, episodes), service.Now), default);
        var progress = new PlaybackProgress(new(1, title.ContentId, "s2e8", title.Name, 2, 8), "s2e8", 15000, 150000, 1, false);
        var view = new DetailsView(new(title, null, progress), true, service,
            new(BlurNextUp: true, DetailsLayout: DetailsLayout.Cinematic)) { Width = 1024, Height = 720 };
        window.Content = new Grid { Children = { view } };
        for (var i = 0; i < 100 && view.displayedRows.Length == 0; i++) await Task.Delay(25);
        view.UpdateLayout();

        static ISelectionItemProvider Selection(ChoiceButton pill) => (ISelectionItemProvider)FrameworkElementAutomationPeer
            .CreatePeerForElement(pill).GetPattern(PatternInterface.SelectionItem);
        var pills = view.Seasons.Children.OfType<ChoiceButton>().ToArray();
        check(pills.Length == 8 && pills.Where(p => Selection(p).IsSelected).ToArray() is [{ Tag: 2 }] &&
            pills[^1].Label == UiStrings.Current[LabelKey.EpisodesSpecials] &&
            view.displayedRows.All(row => row.Card.Video.Season == 2),
            $"Season pills select the season in progress and put specials last ({pills.Length} pills, season {view.CurrentSeason})");
        check(view.SeasonGroup.ActualWidth > view.Seasons.ActualWidth &&
            ReferenceEquals(pills[1].Background, App.Current.Resources["Accent"]) &&
            ReferenceEquals(pills[1].Foreground, App.Current.Resources["AccentForeground"]),
            "The active season uses the profile accent inside one group");
        check(view.FindName("ShuffleButton") == null && view.FindName("IncludeWatched") == null &&
            view.Reveal.Visibility == Visibility.Visible, "Episode options retain spoiler controls without shuffle");
        DesignGallery.CheckHover(view.Reveal, "Hidden spoilers", check);

        global::Windows.Foundation.Rect Bounds(FrameworkElement element) => element.TransformToVisual(view.Episodes)
            .TransformBounds(new(0, 0, element.ActualWidth, element.ActualHeight));
        view.Reveal.IsChecked = true;
        view.RevealSpoilers(view.Reveal, new());
        view.UpdateLayout();
        var cinematicTop = Bounds(view.Cards).Top - Bounds(view.Hero).Top;
        var cinematicHeight = view.EpisodeGrid.MinItemHeight;
        check(view.Hero.ActualHeight / view.PageScroll.ActualHeight is >= .66 and <= .70 &&
            Canvas.GetTop(view.SupplementGradient) > view.PageScroll.ActualHeight * .50 &&
            Bounds(pills[0]).Bottom - Bounds(view.Hero).Top < view.PageScroll.ActualHeight,
            "Cinematic leaves the upper half free of the episode fade and the season picker in view");
        check(Bounds(pills[0]).Top >= Bounds(view.Section).Bottom && view.displayedRows[0].SummaryLines == 3,
            "Cinematic keeps seasons below the heading and three-line descriptions");
        var rows = view.displayedRows;
        view.ApplyPreferences(view.preferences with { DetailsLayout = DetailsLayout.Compact });
        view.UpdateLayout();
        check(ReferenceEquals(rows, view.displayedRows) && view.CurrentSeason == 2 && view.Reveal.IsChecked == true &&
            view.displayedRows[0].SummaryLines == 1 && view.EpisodeGrid.MinItemHeight < cinematicHeight &&
            Bounds(view.Cards).Top - Bounds(view.Hero).Top < cinematicTop &&
            Math.Abs(view.Hero.MinHeight - view.PageScroll.ActualHeight * .40) < 1 &&
            Math.Abs(view.Hero.ActualHeight - Canvas.GetTop(view.SupplementGradient) - 200) < 1,
            "Switching to Compact lifts episodes and preserves the active season and spoiler choice");
        foreach (var width in new[] { 1268, 1024, 400 })
        {
            view.Width = width;
            view.FlowDirection = width == 400 ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            view.UpdateLayout();
            view.Episodes.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
            for (var i = 0; i < 100 && (view.PageScroll.VerticalOffset == 0 ||
                view.Cards.TryGetElement(0) == null || view.Cards.TryGetElement(1) == null); i++) await Task.Delay(25);
            view.UpdateLayout();
            var first = Bounds((FrameworkElement)view.Cards.TryGetElement(0));
            var second = Bounds((FrameworkElement)view.Cards.TryGetElement(1));
            check(view.PageScroll.ScrollableWidth == 0 && view.PageScroll.ScrollableHeight > 0 &&
                first.Width > 0 && second.Width > 0 && first.Left >= -1 && second.Right <= view.Episodes.ActualWidth + 1 &&
                (width == 400 ? second.Top >= first.Bottom : second.Left >= first.Right),
                $"Episode cards fit the page and wrap into rows at {width}");
            var columns = view.EpisodeGrid.MaximumRowsOrColumns;
            var nextRow = Bounds((FrameworkElement)view.Cards.GetOrCreateElement(columns));
            check(nextRow.Top >= first.Bottom + 12 && Math.Abs(nextRow.Left - first.Left) < 1,
                $"The next row clears the episode summary at {width}");
            if (width == 400)
                check(Bounds(pills[0]).Top >= Bounds(view.Section).Bottom && Bounds(pills[^1]).Top >= Bounds(pills[0]).Bottom &&
                    pills.All(p => Bounds(p).Left >= -1 && Bounds(p).Right <= view.Episodes.ActualWidth + 1),
                    "Compact RTL season pills wrap without clipping");
            else
                check(Bounds(pills[0]).Left >= Bounds(view.Section).Right &&
                    Bounds(pills[0]).Top < Bounds(view.Section).Bottom && Bounds(pills[0]).Bottom > Bounds(view.Section).Top,
                    $"Compact places the season selector next to the episode heading at {width}");
        }

        var card = (Grid)view.Cards.TryGetElement(0);
        var play = (Button)card.FindName("EpisodePlay");
        var art = (Grid)card.FindName("EpisodeArt");
        check(card.Children.IndexOf(play) > card.Children.IndexOf(art) && !art.IsHitTestVisible &&
            Bounds(play).Equals(Bounds(art)), "The episode hover layer covers the full thumbnail above the artwork");
        var titleBounds = Bounds((TextBlock)card.FindName("EpisodeTitle"));
        check(titleBounds.Height > 0 && titleBounds.Bottom < Bounds(art).Bottom &&
            titleBounds.Top > Bounds((Button)card.FindName("EpisodeWatched")).Bottom,
            "Episode captions sit inside the thumbnail clear of the watched action");
        DesignGallery.CheckHover(play, "Episode thumbnail", check);
        DesignGallery.CheckHover((Button)card.FindName("EpisodeWatched"), "Episode watched action", check);
        DesignGallery.CheckHover(view.Reveal, "Revealed spoilers", check);
        DesignGallery.CheckHover(pills[0], "Other season", check);
        DesignGallery.CheckHover(pills[1], "Selected season", check);
        check(!Selection(pills[0]).IsSelected && Selection(pills[1]).IsSelected && view.CurrentSeason == 2,
            "Hovering season pills keeps the active season");
        var beforeHover = Bounds(card);
        var offset = view.PageScroll.VerticalOffset;
        var top = view.Section.TransformToVisual(view.PageScroll).TransformPoint(default).Y;
        view.SetEpisodeHover(top + 2);
        view.UpdateLayout();
        check(view.PageScroll.VerticalScrollBarVisibility is ScrollBarVisibility.Auto or ScrollBarVisibility.Visible &&
            Bounds(card).Equals(beforeHover) && view.PageScroll.VerticalOffset == offset,
            "Hovering episodes shows the page scrollbar without moving the cards or scrolling the page");
        view.SetEpisodeHover(top - 2);
        check(view.PageScroll.VerticalScrollBarVisibility == ScrollBarVisibility.Hidden && view.PageScroll.ScrollableHeight > 0,
            "Leaving episodes hides the scrollbar while preserving vertical scrolling");
        var bottom = view.Episodes.TransformToVisual(view.PageScroll).TransformPoint(default).Y + view.Episodes.ActualHeight;
        view.SetEpisodeHover(bottom - 1);
        check(view.PageScroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto, "The last episode still shows the scrollbar");
        view.SetEpisodeHover(bottom);
        check(view.PageScroll.VerticalScrollBarVisibility == ScrollBarVisibility.Hidden, "Credits end the episode hover region");
        view.SetEpisodeHover(top + 2);
        view.SetEpisodeHover(null);
        view.UpdateLayout();
        check(view.PageScroll.VerticalScrollBarVisibility == ScrollBarVisibility.Hidden &&
            Bounds(card).Equals(beforeHover) && view.PageScroll.VerticalOffset == offset,
            "Leaving the page clears episode hover without shifting the layout");

        view.Reveal.IsChecked = false;
        view.RevealSpoilers(view.Reveal, new());
        var source = view.displayedRows;
        view.Search("Title 4");
        check(view.Cards.ItemsSourceView.Count == 0 && view.NoMatchingEpisodes.Visibility == Visibility.Visible,
            "Episode search cannot expose a hidden spoiler");
        view.Reveal.IsChecked = true;
        view.RevealSpoilers(view.Reveal, new());
        check(view.displayedRows == source && source.All(item => !item.Obscured), "Spoiler changes keep the same episode list");
        check(view.Cards.ItemsSourceView.Count == 1 && ReferenceEquals(view.Cards.ItemsSourceView.GetAt(0), source[3]),
            "Revealing spoilers refreshes episode search");
        view.UpdateLayout();
        view.SubmitSearch();
        check(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(view.XamlRoot) is Button focused &&
            AutomationProperties.GetAutomationId(focused) == "DetailsEpisode-2-4",
            "Submitting episode search focuses the first playable result");
        view.Search("");
        check(view.Cards.ItemsSourceView.Count == 10, "Clearing the title-bar query restores the season");

        Selection(pills[0]).Select();
        for (var i = 0; i < 100 && !Selection(pills[0]).IsSelected; i++) await Task.Delay(25);
        check(Selection(pills[0]).IsSelected && !Selection(pills[1]).IsSelected &&
            AutomationProperties.GetAutomationId(pills[0]) == "DetailsSeason-1" && view.SearchPlaceholder.Contains(pills[0].Label) &&
            view.displayedRows.Length == 10 && view.displayedRows.All(row => row.Card.Video.Season == 1),
            "Selecting a season updates the active pill, episodes and title-bar search");

        var resumable = view.Entry;
        var unplayed = resumable with { Progress = null, InLibrary = false };
        var hidden = resumable with { Progress = progress with { HistoryOnly = true } };
        view.UpdateEntry(unplayed);
        view.SetNeedsProvider(true);
        view.FocusPrimaryAction();
        view.PageScroll.ChangeView(null, 0, null, true);
        view.UpdateLayout();
        check(view.Play.Visibility == Visibility.Collapsed && view.Save.FocusState != FocusState.Unfocused &&
            view.Unavailable.Visibility == Visibility.Collapsed, "Series with cards focus the sole library action and omit the generic episode chooser");
        DesignGallery.CheckHover(view.Save, "Add series to library", check);
        var saves = 0;
        view.SaveRequested += (_, _) => saves++;
        ((IInvokeProvider)new ButtonAutomationPeer(view.Save).GetPattern(PatternInterface.Invoke)).Invoke();
        for (var i = 0; i < 100 && saves == 0; i++) await Task.Delay(25);
        check(saves == 1 && !view.actionsOpen, "The direct library button invokes Save once without opening More");
        foreach (var width in new[] { 400, 1024 })
        {
            view.Width = width;
            view.FlowDirection = width == 400 ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            view.UpdateLayout();
            check(Bounds(view.Rating).Left >= Bounds(view.Metadata).Right &&
                Bounds(view.Rating).Bottom <= Bounds(view.Facts).Bottom + 1 &&
                Bounds(view.Genres).Top >= Bounds(view.Rating).Bottom + view.Genres.Margin.Top - 1,
                $"IMDb stays beside the runtime and clear of the genres at {width}");
            view.CriticScore.Score = new(100, "tv/series", null);
            view.UpdateLayout();
            check(view.CriticScore.ActualWidth > 0 &&
                (Bounds(view.CriticScore).Left >= Bounds(view.Rating).Right || Bounds(view.CriticScore).Top >= Bounds(view.Rating).Bottom) &&
                Bounds(view.CriticScore).Bottom <= Bounds(view.Facts).Bottom + 1 &&
                Bounds(view.Genres).Top >= Bounds(view.CriticScore).Bottom + view.Genres.Margin.Top - 1,
                $"Rotten Tomatoes fits alongside IMDb or wraps above the genres at {width}");
            view.CriticScore.Score = null;
            view.UpdateLayout();
            if (width == 400)
            {
                var genreTop = Bounds(view.Genres).Top;
                view.TmdbScore.Text = "8.2";
                view.Tmdb.Visibility = Visibility.Visible;
                view.UpdateLayout();
                check(view.Tmdb.ActualHeight > 0 && Bounds(view.Tmdb).Top >= Bounds(view.Rating).Bottom &&
                    Bounds(view.Tmdb).Bottom <= Bounds(view.Facts).Bottom + 1 &&
                    Bounds(view.Genres).Top >= Bounds(view.Tmdb).Bottom + view.Genres.Margin.Top - 1,
                    "A wrapped second rating occupies its own row above the genres");
                view.Tmdb.Visibility = Visibility.Collapsed;
                view.UpdateLayout();
                check(Math.Abs(Bounds(view.Genres).Top - genreTop) < 1,
                    "Hiding the second rating releases its row without resizing the window");
            }
            var gap = Bounds(view.Section).Top - Bounds(view.Synopsis).Bottom;
            check(view.HasDirectAction(view.Save, LabelKey.HeroAddToLibrary) &&
                view.SaveIcon.Glyph == "\uE710" && AutomationProperties.GetItemStatus(view.Save) == "" &&
                view.SaveText.Text == UiStrings.Current[LabelKey.HeroAddToLibrary] && view.SaveText.ActualWidth > 0 &&
                view.Save.ActualHeight == DesignMetrics.Size("CommandHeight") && view.Save.ActualWidth > view.Save.ActualHeight &&
                Bounds(view.Save).Left >= Bounds(view.Facts).Right && Bounds(view.Save).Right <= Bounds(view.Info).Right + 1 &&
                gap is >= 0 and <= 36 && Bounds(view.Save).Bottom <= Bounds(view.Synopsis).Top &&
                view.Hero.ActualHeight <= view.PageScroll.ViewportHeight * .65,
                $"Series fit a compact Add to library pill beside metadata with no empty playback row at {width}");
            var synopsisTop = Bounds(view.Synopsis).Top;
            view.UpdateEntry(unplayed with { InLibrary = true });
            view.UpdateLayout();
            check(view.HasDirectAction(view.Save, LabelKey.HeroRemoveFromLibrary) &&
                view.SaveIcon.Glyph == "\uE73E" && AutomationProperties.GetItemStatus(view.Save) == UiStrings.Current[LabelKey.ActionSaved] &&
                ReferenceEquals(view.Save.Background, App.Current.Resources["Accent"]) &&
                ReferenceEquals(view.Save.Foreground, App.Current.Resources["AccentForeground"]) &&
                view.SaveText.Text == UiStrings.Current[LabelKey.ActionSaved] && view.SaveText.ActualWidth > 0 &&
                Math.Abs(Bounds(view.Synopsis).Top - synopsisTop) < 1 && view.PageScroll.ScrollableWidth == 0,
                $"Saving updates the pill and its removal action without shifting the synopsis at {width}");
            view.UpdateEntry(hidden);
            view.UpdateLayout();
            check(view.More.Visibility == Visibility.Visible && !view.actionsOpen &&
                view.SecondaryActions.Visibility == Visibility.Collapsed && view.Save.FocusState == FocusState.Keyboard &&
                view.More.Focus(FocusState.Keyboard),
                $"A second series action keeps Save focused and adds a closed, keyboard-accessible More button at {width}");
            gap = Bounds(view.Section).Top - Bounds(view.Synopsis).Bottom;
            var before = Bounds(view.More);
            view.MoreActions(view.More, new());
            view.StopActionMotion();
            view.UpdateLayout();
            check(Math.Abs(Bounds(view.More).Left - before.Left) < 1 &&
                Math.Abs(Bounds(view.Synopsis).Bottom - Bounds(view.Section).Top + gap) < 1 &&
                view.SaveText.Visibility == Visibility.Collapsed && view.Save.ActualWidth == view.More.ActualWidth &&
                view.History.FocusState == FocusState.Keyboard && view.PageScroll.ScrollableWidth == 0,
                $"Opening series actions keeps More and the episode section in place at {width}");
            view.UpdateEntry(unplayed);
            view.UpdateLayout();
            check(view.Save.FocusState == FocusState.Keyboard && view.HasDirectAction(view.Save, LabelKey.HeroAddToLibrary) && !view.actionsOpen,
                $"Removing an action while More is open leaves just the direct button at {width}");
        }
        view.ApplyPreferences(view.preferences with { DetailsLayout = DetailsLayout.Cinematic });
        view.UpdateLayout();
        check(view.Play.Visibility == Visibility.Collapsed && Bounds(view.Save).Top >= Bounds(view.Synopsis).Bottom &&
            view.Save.ActualHeight == DesignMetrics.Size("HeroHeight"),
            "Cinematic series keep the direct library action below the synopsis until an episode can resume");
        view.CheckTrailerLayout(check);
        view.ApplyPreferences(view.preferences with { DetailsLayout = DetailsLayout.Compact });
        view.UpdateLayout();
        view.CheckTrailerLayout(check);
        view.Width = 320;
        view.UpdateLayout();
        var compactTop = Bounds(view.Save).Top;
        check(compactTop >= Bounds(view.Synopsis).Bottom && Bounds(view.Save).Bottom <= Bounds(view.Section).Top &&
            Math.Abs(Bounds(view.Save).Left - Bounds(view.Synopsis).Left) < 1 &&
            view.Save.ActualHeight == DesignMetrics.Size("CommandHeight") && view.PageScroll.ScrollableWidth == 0,
            "The library pill gets its own compact row when the facts and label cannot fit together");
        view.UpdateEntry(unplayed with { InLibrary = true });
        view.UpdateLayout();
        DesignGallery.CheckHover(view.Save, "Saved series", check);
        check(Math.Abs(Bounds(view.Save).Top - compactTop) < 1 && view.SaveText.Text == UiStrings.Current[LabelKey.ActionSaved],
            "The Saved pill stays in the same row on small screens");
        view.titleDetails = new(title, []);
        view.SetNeedsProvider(true);
        check(view.Play.Visibility == Visibility.Visible && view.PlayText.Text == UiStrings.Current[LabelKey.WindowsConnectToPlay] &&
            view.SaveText.Visibility == Visibility.Collapsed && view.Save.Width == view.More.Width,
            "Provider setup remains reachable for a series with no episodes");
        view.SetNeedsProvider(false);
        view.UpdateEntry(resumable);
        view.UpdateLayout();
        check(view.Play.Visibility == Visibility.Visible && view.PlayText.Text.Contains("S2 E8") &&
            Bounds(view.Play).Top >= Bounds(view.Synopsis).Bottom, "A specific episode restores the series Resume action");
        await CheckDirectActionsAsync(window, hidden, check);
    }
}
