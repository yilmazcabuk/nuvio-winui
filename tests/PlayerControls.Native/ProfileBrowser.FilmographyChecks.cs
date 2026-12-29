using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Details;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Details;
using Nuvio.Domain.Accounts;

namespace Nuvio.Desktop.Home;

internal sealed partial class ProfileBrowser
{
    private sealed class SampleCredits : IPersonFilmography
    {
        private int attempts;

        public Task<CharacterCredits> CharactersAsync(string imdbTitleId, IReadOnlySet<string> requested, CancellationToken ct) =>
            throw new InvalidOperationException("Private credits should not trigger a character lookup.");

        public Task<FilmographyCredit[]?> FindByTmdbIdAsync(int tmdbPersonId, CancellationToken ct) =>
            throw new InvalidOperationException("The fixture only supplies IMDb IDs.");

        public Task<FilmographyCredit[]?> FindAsync(string imdbPersonId, CancellationToken ct) =>
            Task.FromResult<FilmographyCredit[]?>(++attempts == 1 ? null : imdbPersonId == "nm1234567" ?
                [new(new("movie-fixture", "movie", "Test film"), "Pilot"),
                 new(new("movie-other", "movie", "Film") { ReleaseInfo = "2024" }),
                 new(new("series-fixture", "series", "Test series") { ReleaseInfo = "2025" }, "Detective", 123),
                 new(new("movie-undated", "movie", "Another film"), "Navigator")] : []);
    }

    private async Task CheckFilmographyAsync(DetailsView details, Action<Button> invoke, Action<bool, string> check)
    {
        var portrait = details.BindTestCredit();
        portrait.Focus(FocusState.Keyboard);
        check(new ButtonAutomationPeer(portrait).GetName() == "A. Actor · Pilot",
            "Portrait buttons announce the person and character");
        invoke(portrait);
        await Task.Delay(350);
        var page = (FilmographyView)CurrentPage!;
        var titles = (GridView)page.FindName("Titles");
        var retry = (Button)page.FindName("Retry");
        DesignGallery.CheckHover(retry, "Retry filmography", check);
        invoke(retry);
        for (var i = 0; i < 100 && titles.ContainerFromIndex(1) == null; i++) await Task.Delay(25);
        check(retry.Visibility == Visibility.Collapsed && titles.Items.Count > 0, "Retry loads filmography after a failed lookup");
        FilmographyGroup[] Groups() => titles.ItemsSource is ICollectionView { CollectionGroups: { } sections }
            ? sections.Cast<ICollectionViewGroup>().Select(group => (FilmographyGroup)group.Group).ToArray() : [];

        var caption = (TitleBarLayout)App.Current.Resources["TitleBarLayout"];
        var originalHeight = caption.Inset.Top;
        try
        {
            caption.SetHeight(48);
            page.UpdateLayout();
            check(page.FindName("Backdrop") is FrameworkElement backdrop && backdrop.Margin.Top == -48 &&
                backdrop.Margin.Equals(caption.BackdropMargin), "Filmography backdrop extends through the title bar");
        }
        finally { caption.SetHeight(originalHeight); }

        var all = (ChoiceButton)page.FindName("All");
        var movies = (ChoiceButton)page.FindName("Movies");
        var series = (ChoiceButton)page.FindName("Series");
        foreach (var pill in new[] { all, movies, series })
            DesignGallery.CheckHover(pill, $"Filmography {pill.Name}", check);
        check(all.Selected && titles.Items.Count == 3 && ((TextBlock)page.FindName("Context")).Text.Contains("Pilot"),
            "A portrait opens other movies and series with the current character in the header");
        var groups = Groups();
        check(groups is [{ Count: 2 }, { Count: 1 }] &&
            groups[0].Label == UiStrings.Current[LabelKey.MediaMovies] &&
            groups[1].Label == UiStrings.Current[LabelKey.MediaSeries] &&
            groups[0].Items is [{ Name: "Film" }, { Name: "Another film" }] &&
            groups[1].Items is [{ Name: "Test series" }] &&
            titles.Items.Cast<TitleCard>().SequenceEqual(groups.SelectMany(group => group.Items)),
            "The All tab lists movies before series with localized headings and accurate counts");
        var movieRoot = (FrameworkElement)((GridViewItem)titles.ContainerFromIndex(0)).ContentTemplateRoot;
        var undatedRoot = (FrameworkElement)((GridViewItem)titles.ContainerFromIndex(1)).ContentTemplateRoot;
        check(((TextBlock)movieRoot.FindName("PosterMetadata")).Text == "2024" &&
            string.IsNullOrWhiteSpace(((TextBlock)undatedRoot.FindName("PosterMetadata")).Text),
            "Filmography posters show only a year when available and leave undated credits blank");
        var role = (TextBlock)undatedRoot.FindName("CharacterName");
        check(role.IsLoaded && role.Text == "Navigator" && role.ActualHeight > 0 &&
            ((TitleCard)titles.Items[1]).LibraryLabel.Contains("Navigator"),
            "A filmography poster shows and announces its own character instead of the original one");
        var missing = (TextBlock)movieRoot.FindName("CharacterName");
        check(string.IsNullOrWhiteSpace(missing.Text) && Grid.GetRow(missing) > Grid.GetRow(role) &&
            Math.Abs(((FrameworkElement)movieRoot.FindName("PosterArt")).ActualHeight -
                     ((FrameworkElement)undatedRoot.FindName("PosterArt")).ActualHeight) < 1,
            "Missing characters keep the poster heights aligned without a generic cast label");
        check(((TextBlock)page.FindName("Attribution")).Text.Contains("Wikipedia"),
            "Article-derived filmography roles include the source");
        page.Search("series");
        await Task.Delay(150);
        check(all.Selected && titles.Items.Count == 1 && Groups() is [{ Count: 1, Label: var label }] &&
            label == UiStrings.Current[LabelKey.MediaSeries], "Searching All hides empty sections and retains the matching heading");
        page.Search("no matching titles");
        await Task.Delay(150);
        check(titles.Items.Count == 0 && Groups().Length == 0, "An empty search result leaves no filmography headings");
        page.Search("");
        await Task.Delay(150);
        check(Groups().Length == 2 && titles.Items.Count == 3, "Clearing search restores both filmography sections");
        invoke(movies);
        await Task.Delay(150);
        check(movies.Selected && Groups().Length == 0 && titles.Items.Count == 2 &&
            titles.Items.Cast<TitleCard>().All(card => card.Entry.Title.ContentType == "movie"),
            "Movies filter shows a single grid without section headings");
        invoke(all);
        await Task.Delay(150);
        check(all.Selected && Groups().Length == 2 && titles.Items.Count == 3, "Switching back to All restores grouping");
        invoke(series);
        await Task.Delay(150);
        check(series.Selected && Groups().Length == 0 && titles.Items.Count == 1 && ((TitleCard)titles.Items[0]).Name == "Test series",
            "Series filter keeps only series without a duplicate heading");
        page.Search("film");
        check(titles.Items.Count == 0, "Search respects the active filmography filter");
        page.Search("TEST");
        await Task.Delay(200);
        var card = (GridViewItem)titles.ContainerFromIndex(0);
        var filtered = (FrameworkElement)card.ContentTemplateRoot;
        check(((TextBlock)filtered.FindName("CharacterName")).Text == "Detective" &&
            ((TextBlock)filtered.FindName("PosterMetadata")).Text == "2025",
            "Filtered series posters keep the correct character and year without a media badge");
        card.Focus(FocusState.Keyboard);
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(card);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        await Task.Delay(350);
        check(CurrentPage is DetailsView opened && opened.Entry.Title.ContentId == "series-fixture" && !opened.Entry.InLibrary,
            "A filmography result opens Details without adding the title to the library");
        GoBack();
        await Task.Delay(200);
        check(CurrentPage == page && series.Selected && page.SearchText == "TEST" && titles.Items.Count == 1 &&
            ReferenceEquals(FocusManager.GetFocusedElement(page.XamlRoot), card),
            "Back restores filmography filters, search and poster focus");
        page.GoBack();
        await Task.Delay(200);
        check(CurrentPage == details && ReferenceEquals(FocusManager.GetFocusedElement(details.XamlRoot), portrait),
            "Back from filmography restores the original portrait focus");
    }
}
