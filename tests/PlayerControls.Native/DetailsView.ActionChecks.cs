using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Domain.Playback;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    private void CheckDetailActions(Action<bool, string> check)
    {
        DesktopMotion.Reduced = true;
        CloseActions();
        foreach (var width in new[] { 400, 1024 })
        {
            Width = width;
            UpdateLayout();
            More.Focus(FocusState.Keyboard);
            MoreActions(More, new());
            UpdateLayout();
            check(Watched.FocusState == FocusState.Keyboard && ActionHint.Text == AutomationProperties.GetName(Watched),
                $"Keyboard activation focuses and labels the first action at {width}");
            CloseActions();
            check(More.FocusState == FocusState.Keyboard && SecondaryActions.Visibility == Visibility.Collapsed,
                "Closing actions restores focus to More");
            Supplement.Visibility = Visibility.Visible;
            SetDetailsBusy(true);
            UpdateLayout();
            var start = Section.TransformToVisual(Supplement).TransformPoint(default).X;
            var headingWidth = Section.ActualWidth;
            SetDetailsBusy(false);
            UpdateLayout();
            check(headingWidth > 0 && Section.ActualWidth == headingWidth &&
                Section.TransformToVisual(Supplement).TransformPoint(default).X == start,
                $"Refreshing details leaves the section heading in place at {width}");
            Supplement.Visibility = Visibility.Collapsed;
        }

        SetNeedsProvider(true);
        UpdateEntry(Entry);
        check(PlayText.Text == UiStrings.Current[LabelKey.WindowsConnectToPlay] &&
            AutomationProperties.GetName(Play) == PlayText.Text, "Setup label survives entry changes");
        SetNeedsProvider(false);
        check(PlayText.Text == UiStrings.Current[LabelKey.ActionPlay], "A configured movie plays normally");
        var unsupported = new DetailsView(new(new("unknown", "radio", "Radio"), null, null), true);
        check(unsupported.Unavailable.Visibility == Visibility.Visible && unsupported.RemoveUnavailable.Visibility == Visibility.Visible &&
            unsupported.Actions.Visibility == Visibility.Collapsed, "Library removal is independent of playback");
        var progress = new PlaybackProgress(new(1, "series", "e8", "Series", 1, 8), "e8", 15000, 150000, 1, false);
        var series = new DetailsView(new LibraryEntry(new("series", "series", "Series"), null, progress), true);
        check(series.PreferredEpisode(1) == 8 && series.PreferredEpisode(2) == null, "Episode positioning respects the season");
        var cards = Enumerable.Range(1, 10).Select(i => new EpisodeCard(new($"e{i}", 2, i, $"Title {i}"),
            false, false, true, null, null, 0)).ToArray();
        series.ShowSeason(2, cards);
        var source = series.displayedRows;
        series.Search("Title 4");
        check(series.Cards.Items.Count == 0 && series.NoMatchingEpisodes.Visibility == Visibility.Visible,
            "Episode search cannot expose a hidden spoiler");
        series.ShowSeason(2, cards.Select(card => card with { Obscured = false }).ToArray());
        check(series.displayedRows == source && source.All(item => !item.Obscured), "Spoiler changes keep the same episode list");
        check(series.Cards.Items.Count == 1 && ReferenceEquals(series.Cards.Items[0], source[3]),
            "Revealing spoilers refreshes episode search");
        series.Search("");
        check(series.Cards.Items.Count == 10, "Clearing the title-bar query restores the season");
    }
}
