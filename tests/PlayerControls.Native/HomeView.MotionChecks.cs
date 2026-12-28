using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Settings;
using Nuvio.Windows.Artwork;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    internal static async Task CheckMotionAsync(Window window, List<string> results)
    {
        Environment.SetEnvironmentVariable("NUVIO_TEST_PROFILE", Guid.NewGuid().ToString("N"));
        var directory = DesktopServices.ProfileRoot();
        using var services = new DesktopServices();
        var profile = services.ForGuest(null);
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        CoverSource.AllowCatalogDirectory(assets);
        var fixtures = Enumerable.Range(1, 4).Select(i => new LibraryTitle($"fixture{i}", i == 4 ? "series" : "movie", $"Title {i}")
        {
            Genres = [i % 2 == 0 ? "Drama" : "Comedy"],
            Background = new Uri(Path.Combine(assets, "Wordmark.png")).AbsoluteUri
        }).ToArray();
        var model = new HomeViewModel(profile.Library, profile.Catalog, profile.Saved, profile.Settings, profile.Sync,
            profile.NextUp, fixtures, null, "Test", profile.Tracking, profile.Collections);
        var home = new HomeView(model, window.AppWindow.Id) { Width = 1060, Height = 680 };
        var search = new TitleBarSearchBox { Width = 360 };
        var query = (TextBox)search.FindName("Query");
        search.SetTarget(home);
        home.BackChanged += () => search.SetTarget(home);
        var root = new Grid { Children = { home, search } };
        var reduced = DesktopMotion.Reduced;
        try
        {
            DesktopMotion.Reduced = false;
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            home.Loaded += (_, _) => ready.TrySetResult();
            window.Content = root;
            window.Activate();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            LaunchMark.Show(root);
            if (DesktopMotion.Enabled)
            {
                var sheet = (Image)((Canvas)((Grid)root.Children[1]).Children[0]).Children[0];
                await Until(() => sheet.Source is BitmapImage { PixelWidth: 2688, PixelHeight: 3024 });
                await Until(() => root.Children.Count == 2);
                Check(home.IsLoaded, "Launch animation decodes and releases its layer while Home stays mounted");
            }
            await model.RestoreAsync();
            await model.ReloadAsync();
            var preview = new Image();
            await Until(() => home.Dots.Children.Count == 4 && home.HeroImage.CopyPictureTo(preview));
            home.UpdateLayout();
            model.BeginProfileLoad();
            Check(model.RefreshingTitles && !model.WaitingForTitles && model.Empty == Visibility.Collapsed &&
                home.ViewDetails.Background == Brush("Accent"), "Cached titles remain visible with progress and a primary Details action");
            model.EndProfileLoad(false);
            home.SelectFeatured(1);
            Check((home.PreviousImage.Source != null) == DesktopMotion.Enabled, "Only an animated change keeps an outgoing frame");
            await Task.Delay(60);
            home.SelectFeatured(3);
            home.SelectFeatured(2);
            await Task.Delay(520);
            home.UpdateLayout();
            Check(model.SelectedIndex == 2 && home.PreviousImage.Source == null && home.outgoingMotion == null &&
                home.Dots.Children.OfType<Button>().All(dot => dot.Width == 40 && dot.Height == 40) &&
                home.Dots.Children.OfType<Button>().Select(dot => ((Border)dot.Content).Width).SequenceEqual(new double[] { 8, 8, 32, 8 }),
                "Rapid pager reversal settles on one selected title and releases old artwork");

            await profile.Settings.SaveAsync(new(DesktopNavigation: DesktopNavigationLayout.Sidebar));
            model.ApplySettings();
            query.Focus(FocusState.Keyboard);
            query.Text = "Title 2";
            await Until(() => model.Results.Count == 1 && home.shownSearch is ("Title 2", true));
            Check(home.active == home.SearchTab && query.FocusState != FocusState.Unfocused,
                "Search results reveal without taking focus from the query");
            if (DesktopMotion.Enabled)
            {
                home.UpdateLayout();
                var tile = (FrameworkElement)home.ResultGrid.ContainerFromIndex(0);
                tile.CenterPoint = new(tile.ActualSize / 2, 0);
                home.SpringCard(tile, 1.045f);
                home.SpringCard(tile, 1);
                home.ResetCard(tile, new());
                Check(tile.Scale == System.Numerics.Vector3.One, "Recycled posters reset a returning hover spring");
            }

            DesktopMotion.Reduced = true;
            home.ShowPage(home.HomeTab);
            home.SelectFeatured(0);
            LaunchMark.Show(root);
            Check(home.pagerMotion == null && home.PreviousImage.Source == null && !home.rotation.IsEnabled &&
                root.Children.Count == 2 && home.SelectionOffset.Y == -84,
                "Reduced motion skips the intro, sidebar travel, paging and rotation");
            DesktopMotion.Reduced = false;
            var progress = new ProgressBar { Minimum = 0, Maximum = 100 };
            progress.DataContextChanged += home.RebindProgress;
            root.Children.Add(progress);
            await Until(() => progress.IsLoaded);
            ChangeProgress("first", 20);
            Check(progress.Tag == null, "A new title starts at its actual progress");
            ChangeProgress("first", 42);
            Check((progress.Tag != null) == DesktopMotion.Enabled, "Only a changed checkpoint animates");
            ChangeProgress("second", 10);
            Check(progress.Tag == null && progress.Value == 10, "Rebinding to a different episode cancels the previous fill");
            root.Children.Remove(progress);

            void ChangeProgress(string video, int percent)
            {
                var point = new Domain.Playback.PlaybackProgress(new(1, "show", video, "Test"), video,
                    percent * 10000, 1000000, 1, false, percent);
                progress.Value = percent;
                progress.DataContext = new ContinuationCard(new(fixtures[0], null, point), model.Layout, model.Settings.Current);
            }

            home.ResumePanel.Visibility = Visibility.Visible;
            home.AnimateResume(show: true);
            await Task.Delay(50);
            home.AnimateResume(show: false);
            await Until(() => home.ResumePanel.Visibility == Visibility.Collapsed);
            Check(home.ResumeOffset.Y == 0, "Interrupted resume prompt releases the offset on dismissal");
            await home.CheckDiscoveryAsync(profile, query, Check);
            await Streams.StreamsView.CheckMotionAsync(window, results, profile);
            await Downloads.DownloadsView.CheckMotionAsync(window, results, profile);
            await Calendar.CalendarView.CheckMotionAsync(window, results, profile);
        }
        finally
        {
            DesktopMotion.Reduced = reduced;
            CoverSource.AllowCatalogDirectory(null);
            model.Cancel();
            window.Content = null;
            await profile.Downloads.StopAsync();
            profile.Plugins.Dispose();
            profile.Cloud.Dispose();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        static async Task Until(Func<bool> condition)
        {
            for (var i = 0; i < 150 && !condition(); i++) await Task.Delay(25);
            if (!condition()) throw new TimeoutException("Timed out waiting for a motion fixture.");
        }

        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            results.Add(name);
        }
    }
}
