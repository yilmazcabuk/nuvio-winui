using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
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
            if (DesktopMotion.EffectsEnabled)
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
                home.PlayFeature.Background == Brush("CinematicAccent") && home.PlayFeature.Foreground == Brush("CinematicInk") &&
                home.FeatureTools.Background == Brush("ArtworkGlass") && home.ViewDetails.Visibility == Visibility.Visible,
                "Cached titles retain the primary playback action and the secondary control group");
            model.EndProfileLoad(false);
            home.SelectFeatured(1);
            Check((home.PreviousImage.Source != null) == DesktopMotion.EffectsEnabled, "Only an animated change keeps an outgoing frame");
            await Task.Delay(60);
            home.SelectFeatured(3);
            home.SelectFeatured(2);
            await Task.Delay(520);
            home.UpdateLayout();
            Check(model.SelectedIndex == 2 && home.PreviousImage.Source == null && home.outgoingMotion == null &&
                home.Dots.Children.OfType<Button>().All(dot => dot.Width == 40 && dot.Height == 40) &&
                home.Dots.Children.OfType<Button>().Select(dot => ((Border)dot.Content).Width).SequenceEqual(new double[] { 8, 8, 32, 8 }),
                "Rapid pager reversal settles on one selected title and releases old artwork");
            DesignGallery.CheckHovers(home.HeroInfo, "Featured actions", Check);
            home.PagerEntered(home.Dots, null!);
            Check(home.readingPager && (home.rotation == null || home.rotationPaused), "Hovering over the featured pager pauses rotation");
            DesignGallery.CheckHovers(home.PagerSurface, "Featured pager", Check);
            home.PagerExited(home.Dots, null!);
            Check(!home.readingPager && model.SelectedIndex == 2, "Leaving the pager releases rotation without changing titles");

            if (DesktopMotion.EffectsEnabled)
            {
                // Keep the real pointer outside the test while exercising hover explicitly.
                home.IsHitTestVisible = false;
                query.Focus(FocusState.Programmatic);
                home.reading = false;
                home.SelectFeatured(1);
                var clock = home.rotation ?? throw new InvalidOperationException("Featured countdown did not start");
                var seconds = profile.Settings.Current.RotationSeconds;
                var pill = (Border)((ChoiceButton)home.Dots.Children[1]).Content;
                var fill = (TranslateTransform)pill.Child.RenderTransform;
                var travel = SelectedPillWidth - pill.Height;
                var compactTravel = home.CompactProgress.Width - home.CompactProgress.Height;
                clock.Seek(TimeSpan.FromSeconds(seconds / 2.0));
                await Until(() => Math.Abs(fill.X / travel + .5) < .1);
                Check(clock.Duration.TimeSpan == TimeSpan.FromSeconds(seconds) &&
                    Math.Abs(fill.X / travel - home.CompactFillOffset.X / compactTravel) < .02,
                    "Wide and compact progress follow the same configured slide interval");
                home.PagerEntered(home.Dots, null!);
                await Task.Delay(80);
                var paused = fill.X;
                await Task.Delay(180);
                Check(home.rotationPaused && fill.X == paused && model.SelectedIndex == 1,
                    "Hover freezes the active fill and slide together");
                home.PagerExited(home.Dots, null!);
                await Until(() => fill.X > paused);
                Check(home.rotation == clock, "Leaving the pager resumes the same countdown");
                clock.Seek(TimeSpan.FromSeconds(seconds - .2));
                await Until(() => model.SelectedIndex == 2);
                Check(home.rotation != null && home.rotation != clock && fill.X == 0,
                    "Finishing the fill advances once and releases the previous indicator");
                DesktopMotion.Reduced = true;
                Check(home.rotation == null && home.CompactProgress.Visibility == Visibility.Collapsed,
                    "Enabling reduced motion cancels the active countdown");
                DesktopMotion.Reduced = false;
                home.IsHitTestVisible = true;
            }

            var shelf = home.SavedSection.Children.OfType<GridView>().Single();
            var saved = (GridViewItem)shelf.ContainerFromIndex(1);
            var savedPresenter = (ListViewItemPresenter)VisualTreeHelper.GetChild(saved, 0);
            var contrast = Nuvio.Desktop.Settings.ProfileAppearance.Contrast.HighContrast;
            if (!contrast)
                Check(savedPresenter.PointerOverBorderBrush is null or SolidColorBrush { Color.A: 0 } &&
                    savedPresenter.PointerOverBackground is SolidColorBrush { Color.A: 0 } &&
                    savedPresenter.PressedBackground is SolidColorBrush { Color.A: 0 },
                    "Home shelf presenters leave the title and gutter clear on hover and press");
            // WinUI resolves programmatic focus using the host's last input device.
            home.Full.Focus(FocusState.Programmatic);
            var returnState = home.Full.FocusState;
            home.posterOrigin = (shelf, model.Saved[1]);
            Check(home.RestorePoster() && saved.FocusState == returnState && saved.UseSystemFocusVisuals,
                "Back restores the same Home item using the current input device");
            home.Full.Focus(FocusState.Keyboard);
            Check(saved.Focus(FocusState.Keyboard) && saved.FocusState == FocusState.Keyboard && saved.UseSystemFocusVisuals,
                "Keyboard navigation still shows the native focus indicator on Home");
            Check(!Control.GetIsTemplateFocusTarget(savedPresenter) &&
                Control.GetIsTemplateFocusTarget((Grid)((Panel)saved.ContentTemplateRoot).Children[0]),
                "Keyboard focus fits the artwork and excludes the caption and gutter");
            home.Full.Focus(FocusState.Programmatic);
            home.Feed.ChangeView(null, 0, null, true);

            await profile.Settings.SaveAsync(new(DesktopNavigation: DesktopNavigationLayout.Sidebar));
            model.ApplySettings();
            query.Focus(FocusState.Keyboard);
            query.Text = "Title 2";
            await Until(() => model.Results.Count == 1 && home.shownSearch is ("Title 2", true));
            Check(home.active == home.SearchTab && query.FocusState != FocusState.Unfocused,
                "Search results reveal without taking focus from the query");
            home.UpdateLayout();
            var item = (GridViewItem)home.ResultGrid.ContainerFromIndex(0);
            if (!contrast)
            {
                var presenter = (ListViewItemPresenter)VisualTreeHelper.GetChild(item, 0);
                Check(home.Shelves.Resources["GridViewItemPointerOverBorderBrush"] is SolidColorBrush { Color.A: 0 } &&
                    home.ResultGrid.Resources["GridViewItemPointerOverBorderBrush"] is SolidColorBrush { Color.A: 0 } &&
                    presenter.PointerOverBorderBrush is null or SolidColorBrush { Color.A: 0 } &&
                    presenter.PointerOverBackground is SolidColorBrush { Color.A: 0 } &&
                    presenter.PressedBackground is SolidColorBrush { Color.A: 0 } && item.UseSystemFocusVisuals,
                    "Posters leave the caption and gutter clear while preserving keyboard focus visuals");
            }
            foreach (var template in new[] { "Poster", "LibraryPoster", "ContinuePoster" })
            {
                var poster = (Panel)((DataTemplate)home.Resources[template]).LoadContent();
                poster.DataContext = new ContinuationCard(model.Shelf[0].Entry, model.Layout, model.Settings.Current);
                root.Children.Add(poster);
                await Until(() => poster.IsLoaded && poster.ActualHeight > 0);
                var art = (FrameworkElement)poster.FindName("PosterArt");
                var tint = (Border)poster.FindName("HoverTint");
                var frame = (Grid)poster.Children[0];
                SetPosterHover(poster, true);
                Check(poster.Scale == Vector3.One && frame.Scale == Vector3.One && poster.Background != null &&
                    Control.GetIsTemplateFocusTarget(frame) && frame.Children.Contains(tint) &&
                    tint.BorderBrush == null && !tint.IsHitTestVisible &&
                    (tint.Opacity > 0) == (!contrast && !DesktopMotion.EffectsEnabled),
                    $"{template} hovers without an outline or moving the caption");
                if (DesktopMotion.EffectsEnabled && !contrast)
                    Check(art.Scale == new Vector3(1.025f, 1.025f, 1) &&
                        art.ScaleTransition?.Duration == TimeSpan.FromMilliseconds(110),
                        $"{template} zooms only the artwork for 110 ms");
                SetPosterHover(poster, false);
                SetPosterHover(poster, true);
                poster.DataContext = new ContinuationCard(model.Shelf[1].Entry, model.Layout, model.Settings.Current);
                Check(art.ScaleTransition == null && art.Scale == Vector3.One && tint.Opacity == 0,
                    $"{template} resets a rapidly reversed hover on recycling");
                DesktopMotion.Reduced = true;
                SetPosterHover(poster, true);
                Check(art.ScaleTransition == null && art.Scale == Vector3.One && (tint.Opacity > 0) == !contrast,
                    $"{template} gives static hover feedback with reduced motion");
                root.Children.Remove(poster);
                await Until(() => !poster.IsLoaded && tint.Opacity == 0);
                DesktopMotion.Reduced = false;
            }

            DesktopMotion.Reduced = true;
            home.ShowPage(home.HomeTab);
            home.SelectFeatured(0);
            LaunchMark.Show(root);
            Check(home.pagerMotion == null && home.PreviousImage.Source == null && home.rotation == null &&
                root.Children.Count == 2 && home.UsesSidebar && home.selectionMotion == null &&
                home.SelectionOffset.Y == 0 && home.SelectionMarker.Height == home.HomeTab.Height,
                "Reduced motion skips the intro, sidebar travel, paging and rotation");
            DesktopMotion.Reduced = false;
            Check(home.RecentRow.ItemContainerTransitions.Count == 0 && home.UpcomingRow.ItemContainerTransitions.Count == 0,
                "Refreshing Continue Watching or Upcoming does not replay item entrance and reorder animations");
            foreach (var template in new[] { "ContinueCard", "ContinueWide", "ContinuePoster" })
            {
                var card = (Panel)((DataTemplate)home.Resources[template]).LoadContent();
                card.DataContext = Checkpoint(template, 25);
                root.Children.Add(card);
                var checkpoint = (ProgressBar)card.FindName("Checkpoint");
                var art = (FrameworkElement)card.FindName("PosterArt");
                var tint = (Border)card.FindName("HoverTint");
                await Until(() => checkpoint.IsLoaded && checkpoint.ActualWidth > 0);
                if (template == "ContinueWide")
                    Check(card.FindName("RemainingTime") is TextBlock { Text: "12m left", ActualWidth: > 0 },
                        "Wide shows the remaining time below the progress bar");
                var track = (Border)((Grid)VisualTreeHelper.GetChild(checkpoint, 0)).Children.Single();
                var fill = (FrameworkElement)track.Child;
                var origin = checkpoint.TransformToVisual(root).TransformPoint(default);
                Check(checkpoint.Tag == null && checkpoint.Value == 25 &&
                    Math.Abs(fill.ActualWidth - track.ActualWidth / 4) <= 1,
                    $"{template} draws the saved checkpoint immediately with a proportional fill");
                SetPosterHover(card, true);
                Check(card.Scale == Vector3.One && checkpoint.Scale == Vector3.One &&
                    checkpoint.TransformToVisual(root).TransformPoint(default).Equals(origin) &&
                    (!DesktopMotion.EffectsEnabled || contrast || art.Scale == new Vector3(1.025f, 1.025f, 1)),
                    $"{template} keeps the hit area and progress fixed while only the artwork zooms");
                SetPosterHover(card, false);
                SetPosterHover(card, true);
                card.DataContext = Checkpoint(template, 55);
                var change = checkpoint.Tag;
                if (template == "ContinueWide")
                    Check(((TextBlock)card.FindName("RemainingTime")).Text == "7m left",
                        "The remaining time updates when a checkpoint changes");
                card.DataContext = Checkpoint(template, 55);
                Check(art.ScaleTransition == null && art.Scale == Vector3.One && tint.Opacity == 0 &&
                    (change != null) == DesktopMotion.EffectsEnabled && ReferenceEquals(change, checkpoint.Tag),
                    $"{template} clears a recycled hover and retains a single active checkpoint animation");
                DesktopMotion.Reduced = true;
                SetPosterHover(card, true);
                Check(checkpoint.Tag == null && checkpoint.Value == 55 && art.Scale == Vector3.One &&
                    (tint.Opacity > 0) == !contrast, $"{template} settles progress and uses static reduced-motion feedback");
                DesktopMotion.Reduced = false;
                card.DataContext = Checkpoint(template, 60);
                root.Children.Remove(card);
                await Until(() => !checkpoint.IsLoaded && checkpoint.Tag == null);
            }
            var wide = (Panel)((DataTemplate)home.Resources["ContinueWide"]).LoadContent();
            var posterUrl = new Uri(Path.Combine(assets, "LaunchMark.png")).AbsoluteUri;
            var series = new ContinuationCard(new(fixtures[^1] with { Poster = posterUrl }, null, null), model.Layout,
                new(WatchStyle: ContinueWatchingStyle.Wide, BlurNextUp: true));
            wide.DataContext = series;
            root.Children.Add(wide);
            var image = (Artwork.CoverImage)wide.FindName("PosterArt");
            await Until(() => image.IsLoaded && image.SourcePath == posterUrl);
            series.ShowResumeArtwork(new("second", 1, 2, "Return")
                { Thumbnail = new Uri(Path.Combine(assets, "Dusk.png")).AbsoluteUri });
            wide.UpdateLayout();
            Check(image.SourcePath == posterUrl && !image.Obscure && series.EpisodeTitle == "Return",
                "Wide keeps the series poster when the episode title and still arrive");
            var regular = model.Layout.Size;
            var episodeProgress = Domain.Playback.PlaybackProgress.Capture(
                new(1, "series", "scaled-episode", "Eclipse", 1, 2), 9 * 60_000, 47 * 60_000, false, 1);
            var scaledEpisode = new ContinuationCard(new(fixtures[^1] with { Name = "Eclipse" }, null, episodeProgress),
                model.Layout, model.Settings.Current);
            scaledEpisode.ShowResumeArtwork(new("scaled-episode", 1, 2, "The last night of the winter expedition"));
            wide.DataContext = scaledEpisode;
            var copy = (Grid)wide.Children[1];
            var titleLine = (TextBlock)((Grid)copy.Children[0]).Children[0];
            var episodeLines = (StackPanel)copy.Children[1];
            var timeLeft = (TextBlock)wide.FindName("RemainingTime");
            var bar = (ProgressBar)wide.FindName("Checkpoint");
            foreach (var width in new[] { 420, 810, 1200, 1500 })
            {
                model.Layout.Resize(width, 1);
                var baseline = model.Layout.Size;
                model.Layout.Resize(width, 2);
                var scaled = model.Layout.Size;
                Check(scaled.Width == baseline.Width && scaled.Height > baseline.Height + 50 &&
                    scaled.PosterTitleHeight > baseline.PosterTitleHeight && !model.Layout.Resize(width + 1, 2),
                    $"200% text expands Wide and Poster rows once at {width} without widening them");
                // Exercise the actual template without changing the user's Windows text settings.
                static void DoubleSize(TextBlock block, double size)
                {
                    block.IsTextScaleFactorEnabled = false;
                    block.FontSize = size * 2;
                }
                DoubleSize(titleLine, scaled.Title);
                foreach (var line in episodeLines.Children.Cast<TextBlock>()) DoubleSize(line, scaled.Metadata);
                DoubleSize(timeLeft, scaled.ProgressLabel);
                wide.UpdateLayout();
                var episodeTitle = (TextBlock)episodeLines.Children[1];
                double Top(FrameworkElement element) => element.TransformToVisual(wide).TransformPoint(default).Y;
                var sample = new RenderTargetBitmap();
                await sample.RenderAsync(wide);
                await Integration.UpdatesDialog.SaveImage(sample, Path.Combine(AppContext.BaseDirectory, $"wide-200-{width}.png"));
                Check(episodeTitle.IsTextTrimmed && episodeTitle.ActualHeight > 0 && timeLeft.Text == "38m left" &&
                    Top(episodeTitle) + episodeTitle.ActualHeight <= Top(bar) + 1 &&
                    Top(bar) + bar.ActualHeight <= Top(timeLeft) && !timeLeft.IsTextTrimmed &&
                    Top(timeLeft) + timeLeft.ActualHeight <= wide.ActualHeight && Control.GetIsTemplateFocusTarget(wide),
                    $"Wide at 200% and {width} separates the episode, progress and remaining time within {wide.ActualHeight:0.#} units");
            }
            model.Layout.Resize(home.Front.ActualWidth - (home.UsesSidebar ? SidebarWidth : 0),
                DesktopMotion.SystemSettings.TextScaleFactor);
            Check(model.Layout.Size == regular, "The original card metrics return after the text scale changes");
            root.Children.Remove(wide);

            var progress = new ProgressBar { Minimum = 0, Maximum = 100 };
            progress.DataContextChanged += home.RebindProgress;
            root.Children.Add(progress);
            await Until(() => progress.IsLoaded);
            ChangeProgress("first", 20);
            Check(progress.Tag == null, "A new title starts at its actual progress");
            ChangeProgress("first", 42);
            Check((progress.Tag != null) == DesktopMotion.EffectsEnabled, "Only a changed checkpoint animates");
            ChangeProgress("second", 10);
            Check(progress.Tag == null && progress.Value == 10, "Rebinding to a different episode cancels the previous fill");
            root.Children.Remove(progress);

            void ChangeProgress(string video, int percent)
            {
                progress.Value = percent;
                progress.DataContext = Checkpoint(video, percent);
            }

            ContinuationCard Checkpoint(string video, int percent)
            {
                var point = new Domain.Playback.PlaybackProgress(new(1, "show", video, "Test"), video,
                    percent * 10000, 1000000, 1, false, percent);
                return new(new(fixtures[0], null, point), model.Layout, model.Settings.Current);
            }

            home.ResumePanel.Visibility = Visibility.Visible;
            home.AnimateResume(show: true);
            await Task.Delay(50);
            DesignGallery.CheckHovers(home.ResumePanel, "Resume prompt", Check);
            home.AnimateResume(show: false);
            await Until(() => home.ResumePanel.Visibility == Visibility.Collapsed);
            Check(home.ResumeOffset.Y == 0, "Interrupted resume prompt releases the offset on dismissal");
            home.ResumePanel.Visibility = Visibility.Visible;
            home.AnimateResume(show: true);
            DesktopMotion.Reduced = true;
            Check(home.motion == null && home.ResumeOffset.Y == 0 && home.ResumePanel.Opacity == 1 &&
                home.ResumePanel.Visibility == Visibility.Visible, "Reducing motion settles an incoming resume prompt");
            home.AnimateResume(show: false);
            Check(home.ResumePanel.Visibility == Visibility.Collapsed, "A static dismissal completes immediately");
            DesktopMotion.Reduced = false;
            await home.CheckDiscoveryAsync(profile, query, Check);
            await CheckPagingAsync(window, profile, Until, Check);
            await CheckFeaturedAsync(window, profile, Until, Check);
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
