using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Details;
using Nuvio.Desktop.Artwork;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;
using Nuvio.Windows.Artwork;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    internal Button BindTestCredit()
    {
        var data = new TitleDetails(Entry.Title, []).WithCredits(
            (CreditProfile[])[new("A. Actor", Character: "Pilot", ImdbId: "nm1234567")], Array.Empty<CreditProfile>());
        creditSource = Task.FromResult(new DetailResult(data));
        Supplement.Visibility = Visibility.Visible;
        ShowCredits(data, false);
        UpdateLayout();
        return (Button)VisualTreeHelper.GetChild(People.Children[0], 0);
    }

    private sealed class DelayedPortraits : ICreditPortraits
    {
        public TaskCompletionSource<string?> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Supports(string manifest, string id) => true;
        public Task<string?> FindAsync(string name, string? imdbId, CancellationToken ct) => Reply.Task;
        public Task<string?> PersonIdAsync(string name, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private async Task CheckCreditsAsync(LibraryTitle title, DelayedPortraits portraits, Action<bool, string> check)
    {
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        string Photo(string file) => new Uri(Path.Combine(assets, file)).AbsoluteUri;
        CoverSource.AllowCatalogDirectory(assets);
        try
        {
            Width = 1024;
            Height = 720;
            var data = new TitleDetails(title, []) { OriginalTitle = "Original", Country = "France", Certification = "PG" }
                .WithCredits((CreditProfile[])[new("Lee Morgan", Character: "Jo"), new("Jules Reyes", Photo("missing.png"), "Pilot"), new("Zoë Lane")],
                    (CreditProfile[])[new("LEE MORGAN", Photo("Dusk.png"))]);
            var people = ShowCredits(data, false);
            UpdateLayout();
            check(people.Length == 3 && people[0].Role == "Director" && people[2].Initials == "ZL" &&
                people[1].Role == "Pilot" && people[2].Role == "" && Credits.Text == "Original   ·   France   ·   PG",
                "The director appears once without a cast label and the other names and title facts remain");
            var images = FindPortraits(People).ToArray();
            var height = CreditSection.ActualHeight;
            check(images.Length == 3 && images.All(image => image.ActualWidth == 112 && image.ActualHeight == 112) &&
                People.RowDefinitions.Count == 1, "Each portrait has a reserved square before decode");
            for (var i = 0; i < 100 && images[0].Picture == null; i++) await Task.Delay(25);
            UpdateLayout();
            check(images[0].Picture != null && images[1].Picture == null && images[2].Picture == null &&
                Math.Abs(height - CreditSection.ActualHeight) < 1, "Decoded, missing and absent portraits keep the same layout");
            DesignGallery.CheckHovers(People, "Person with portrait or initials", check);

            Width = 400;
            FlowDirection = FlowDirection.RightToLeft;
            UpdateLayout();
            check(People.ColumnDefinitions.Count == 2 && People.RowDefinitions.Count == 2 &&
                Grid.GetRow((ContentPresenter)People.Children[2]) == 1 && CreditSection.ActualHeight > height &&
                PageScroll.ScrollableWidth == 0, "Compact RTL credits wrap within the page without a nested scroller");
            var pending = people[2].LoadPhotoAsync(service!, new(data) { PublicCredits = true }, load!.Token);
            check(!pending.IsCompleted, "A pending portrait leaves the other credits usable");
            StopLoading();
            var series = ShowCredits(new TitleDetails(title, []) { Directors = ["A. Writer"] }, true);
            portraits.Reply.SetResult(Photo("Dusk.png"));
            await pending;
            UpdateLayout();
            check(people[2].Photo == null && series.Single().Role == "Creator" && SeriesCreditsHeading.Visibility == Visibility.Visible &&
                CreditSection.Visibility == Visibility.Visible && Credits.Visibility == Visibility.Collapsed &&
                FindPortraits(People).Single().Picture == null, "A refresh ignores a late portrait and labels the series creator");
            ShowCredits(new(title, []), false);
            check(People.Children.Count == 0 && CreditSection.Visibility == Visibility.Collapsed,
                "No credits or facts leave no empty portrait section");
        }
        finally
        {
            CoverSource.AllowCatalogDirectory(null);
        }
    }

    private static IEnumerable<CoverImage> FindPortraits(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is CoverImage picture) yield return picture;
            else foreach (var nested in FindPortraits(child)) yield return nested;
        }
    }
}
