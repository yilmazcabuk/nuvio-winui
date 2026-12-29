using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Nuvio.Application.Details;
using Nuvio.Desktop.Details;
using Nuvio.Domain.Accounts;

namespace Nuvio.Desktop.Home;

internal sealed partial class ProfileBrowser
{
    private sealed class SampleCredits : IPersonFilmography
    {
        public Task<CharacterCredits> CharactersAsync(string imdbTitleId, IReadOnlySet<string> requested, CancellationToken ct) =>
            throw new InvalidOperationException("Private credits should not trigger a character lookup.");

        public Task<LibraryTitle[]?> FindByTmdbIdAsync(int tmdbPersonId, CancellationToken ct) =>
            throw new InvalidOperationException("The fixture only supplies IMDb IDs.");

        public Task<LibraryTitle[]?> FindAsync(string imdbPersonId, CancellationToken ct) =>
            Task.FromResult<LibraryTitle[]?>(imdbPersonId == "nm1234567" ?
                [new("movie-fixture", "movie", "Test film"), new("movie-other", "movie", "Film"),
                 new("series-fixture", "series", "Test series")] : []);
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
        check(titles.Items.Count == 2 && ((TextBlock)page.FindName("Context")).Text.Contains("Pilot"),
            "A portrait opens other movies and series with the current character in the header");
        var series = (ChoiceButton)page.FindName("Series");
        invoke(series);
        await Task.Delay(150);
        check(series.Selected && titles.Items.Count == 1 && ((TitleCard)titles.Items[0]).Name == "Test series",
            "Series filter keeps only series");
        page.Search("film");
        check(titles.Items.Count == 0, "Search respects the active filmography filter");
        page.Search("TEST");
        await Task.Delay(200);
        var card = (GridViewItem)titles.ContainerFromIndex(0);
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
