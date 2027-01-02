using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Library;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private async Task CheckPersonalLibraryAsync(Window window, Grid root, string assets, ContinuationCard card,
        Func<Func<bool>, Task> until, Action<bool, string> check)
    {
        var previous = model.Settings.Current;
        var settings = new LibraryCustomization(PosterStyle.Landscape, 208, PosterHover.Highlight,
            PosterProgress.Circle, ShowRatings: false);
        var panel = new LibraryCustomizationPanel { Value = settings };
        check(panel.Value == settings, "Poster editor preserves all choices including custom widths");
        var poster = (Grid)((DataTemplate)Resources["LibraryPoster"]).LoadContent();
        var art = (PosterImage)poster.FindName("PosterArt");
        var marks = ((Grid)poster.Children[0]).Children.OfType<PosterMarks>().Single();
        var view = new SavedLibraryView(Guid.NewGuid(), "Drama picks", LibrarySort.TitleDescending,
            LibraryFilter.Unwatched, "movie", "Drama", null, null, false, PosterStyle.Square, 128, true);
        try
        {
            await model.Settings.SaveAsync(previous with { Library = settings, RotateFeatured = false });
            model.ApplySettings();
            SelectFeatured(0);
            poster.DataContext = card;
            root.Children.Add(poster);
            await until(() => poster.IsLoaded && art.Landscape != null && marks.Children.Count > 0);
            var layout = (HomeShelfLayout)Resources["ShelfLayout"];
            check(layout.PosterWidth == 208 && layout.PosterHeight == 117 && layout.Bars == Visibility.Collapsed &&
                layout.Ratings == Visibility.Collapsed && marks.Children.OfType<Border>().Single().Child is ProgressRing { Value: 36 },
                "Landscape posters respect custom sizing, circular progress and hidden ratings");
            SetPosterHover(poster, true);
            check(art.Scale == System.Numerics.Vector3.One &&
                (((Border)poster.FindName("HoverTint")).Opacity > 0) == !ProfileAppearance.Contrast.HighContrast,
                "Highlight feedback leaves the picture in place");

            var path = Path.Combine(assets, "Wordmark.png");
            await model.Personal.ChooseArtworkAsync(card.Entry, new(path, path, path), model.Lifetime);
            RefreshUserArtwork();
            await until(() => art.UserImage == path && art.Picture != null && TitleArtwork.UserImage == path);
            check(HeroImage.UserImage == path && model.Shelf[0].Entry.Title.Poster == null,
                "A local artwork choice refreshes the visible poster, banner and logo without changing catalog metadata");
            var details = new Details.DetailsView(card.Entry, false);
            var images = new ArtworkDialog(model, details, window.AppWindow.Id) { XamlRoot = XamlRoot };
            var editing = ShowProfileDialogAsync(images);
            var body = (StackPanel)((ScrollViewer)images.Content).Content;
            var reset = body.Children.OfType<Grid>().SelectMany(row => row.Children.OfType<Button>())
                .Single(button => AutomationProperties.GetName(button) == "Restore default logo");
            await until(() => reset.IsLoaded);
            Invoke(reset);
            await until(() => !reset.IsEnabled);
            Invoke((Button)DialogPresentation.Part(images, "PrimaryButton")!);
            await until(() => editing.IsCompleted);
            check(await editing == ContentDialogResult.Primary && model.Personal.ArtworkFor(card.Entry) == new TitleArtworkChoice(path, path),
                "Artwork dialog resets one image and preserves the other selections");
            await model.EditViewsAsync(view, false);
            ShowPage(LibraryTab);
            LibraryTools.OpenView(view);
            await until(() => model.Results.Count == 1 && model.PinnedViews.Length == 1);
            check(model.Results.Single().Name == "Title 2" && model.PinnedViews[0].Items.Single().Name == "Title 2" &&
                layout.GridStyle == PosterStyle.Square && layout.Options.Style == PosterStyle.Landscape &&
                model.Settings.Current.Sort == previous.Sort, "A smart view keeps separate layout and sort rules alongside its Home row");
            var editor = new SavedViewDialog(model, false, view) { XamlRoot = XamlRoot };
            var saving = ShowProfileDialogAsync(editor);
            var name = ((StackPanel)((ScrollViewer)editor.Content).Content).Children.OfType<TextBox>().Single();
            await until(() => name.IsLoaded);
            name.Text = "Renamed";
            Invoke((Button)DialogPresentation.Part(editor, "PrimaryButton")!);
            await until(() => saving.IsCompleted);
            check(await saving == ContentDialogResult.Primary && editor.Result == (view with { Name = "Renamed" }) &&
                model.PinnedViews.Single().Heading == "Renamed", "Editing a saved view preserves filters and updates its pinned heading");
        }
        finally
        {
            root.Children.Remove(poster);
            LibraryTools.OpenView(null);
            ShowPage(HomeTab);
            await model.EditViewsAsync(view, true);
            await model.Personal.ChooseArtworkAsync(card.Entry, new(), model.Lifetime);
            RefreshUserArtwork();
            await model.Settings.SaveAsync(previous);
            model.ApplySettings();
        }

        static void Invoke(Button button) =>
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    }
}
