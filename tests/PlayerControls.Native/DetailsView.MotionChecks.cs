using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Library;
using Nuvio.Infrastructure.Metadata;
using Nuvio.Infrastructure.Playback;
using Nuvio.Infrastructure.Streams;
using Nuvio.Windows.Artwork;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    internal static async Task CheckMotionAsync(Window window, List<string> results)
    {
        var title = new LibraryTitle("tt0000001", "movie", "Motion test")
        {
            Description = string.Concat(Enumerable.Repeat("A long description wraps across several lines. ", 16))
        };
        using var addons = new AddonStreamProvider();
        using var client = new HttpClient();
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var portraits = new DelayedPortraits();
        var store = new ProtectedMetadataStore(root, bytes => bytes.ToArray(), bytes => bytes);
        var service = new DetailService(new ProfileCatalog(new(addons), new PreviewCatalog(title)),
            new MetadataProvider(addons, client, "", ""), store,
            TimeProvider.System, Random.Shared, portraits);
        await store.WriteAsync(new([], "movie", title.ContentId, ""), "title",
            new DetailResult(new TitleDetails(title, []) { Country = "France" }, service.Now), default);
        var view = new DetailsView(new LibraryEntry(title, null, null), editable: true, service,
            new(DetailsLayout: DetailsLayout.Cinematic)) { Width = 1024, Height = 720 };
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        view.Loaded += (_, _) => loaded.TrySetResult();
        var reduced = DesktopMotion.Reduced;
        try
        {
            DesktopMotion.Reduced = false;
            window.Content = new Grid { Children = { view } };
            window.Activate();
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await WaitForTrimmedSynopsisAsync();
            var height = view.Synopsis.ActualHeight;
            var width = view.Play.ActualWidth;
            Check(height > 0 && view.Expand.Visibility == Visibility.Visible && width > 0,
                $"Details starts with a trimmed synopsis and accessible Play action ({height}, {view.Expand.Visibility}, {width})");
            CheckGradient();
            Check(view.Info.ActualWidth < view.ActualWidth * .56 &&
                Math.Abs(view.Hero.ActualHeight - Canvas.GetTop(view.SupplementGradient) - 100) < 1,
                "Cinematic movies keep the synopsis to one side and delay the fade into credits");
            DesignGallery.CheckHover(view.Expand, "Expand synopsis", Check);
            var groupWidth = view.ActionGroup.ActualWidth;
            var groupStart = view.ActionGroup.TransformToVisual(view.Actions).TransformPoint(default).X;
            Check(view.Save.ActualWidth > 0 && view.Watched.ActualWidth > 0 &&
                groupWidth >= view.Save.ActualWidth + view.Watched.ActualWidth &&
                Math.Abs(groupStart - width - view.CommandRow.Spacing) < 1,
                "Save and Watched share a group beside the fitted Play button");

            view.ToggleSynopsis(view.Expand, new());
            Check((view.synopsisMotion != null) == DesktopMotion.EffectsEnabled,
                "Details respects motion and contrast settings");
            for (var i = 0; i < 100 && view.synopsisMotion != null; i++) await Task.Delay(30);
            view.UpdateLayout();
            Check(view.synopsisMotion == null && view.Synopsis.ActualHeight > height &&
                view.SynopsisRotation.Angle == 180 && double.IsNaN(view.Synopsis.Height),
                "Expanded synopsis returns to automatic height");
            Check(view.ActionGroup.ActualWidth == groupWidth && view.Play.ActualWidth == width,
                "Expanding the synopsis preserves the widths of Play and the direct actions");

            DesktopMotion.Reduced = true;
            view.ToggleSynopsis(view.Expand, new());
            view.UpdateLayout();
            Check(view.synopsisMotion == null && view.Synopsis.ActualHeight == height,
                "Reduced motion restores the synopsis immediately");

            DesktopMotion.Reduced = false;
            view.ToggleSynopsis(view.Expand, new());
            DesktopMotion.Reduced = true;
            view.UpdateLayout();
            Check(view.synopsisMotion == null && view.Synopsis.MaxLines == 0 &&
                view.SynopsisRotation.Angle == 180 && double.IsNaN(view.Synopsis.Height),
                "Enabling reduced motion releases the animated height and keeps the expanded synopsis");
            view.ToggleSynopsis(view.Expand, new());
            view.UpdateLayout();
            DesktopMotion.Reduced = false;
            view.Width = 400;
            view.UpdateLayout();
            CheckGradient();
            view.CheckDetailActions(Check);
            view.CheckTrailerLayout(Check);
            view.CheckMovieLayouts(Check);
            // Realize the active trailer toolbar without starting media or contacting a provider.
            view.TrailerControls.Visibility = view.TrailerSound.Visibility = view.TrailerStop.Visibility = Visibility.Visible;
            view.ArrangeActions();
            DesignGallery.CheckHovers(view.TrailerControls, "Trailer", Check);
            view.TrailerControls.Visibility = view.TrailerSound.Visibility = view.TrailerStop.Visibility = Visibility.Collapsed;
            view.ArrangeActions();
            await WaitForTrimmedSynopsisAsync();
            await view.CheckTitleArtworkAsync(title, Check);
            await view.CheckCreditsAsync(title, portraits, Check);
            var bare = title with { ContentId = "tt1122337", Description = null };
            await store.WriteAsync(new([], "movie", bare.ContentId, ""), "title", new DetailResult(new(bare, []), service.Now), default);
            var movie = new DetailsView(new(bare, null, null), true, service);
            window.Content = movie;
            for (var i = 0; i < 100 && movie.LoadedTitle == null; i++) await Task.Delay(25);
            movie.UpdateLayout();
            Check(movie.LoadedTitle != null && movie.Supplement.Visibility == Visibility.Collapsed && movie.Play.ActualWidth > 0,
                "A movie with no credits, attribution or error omits the empty information section");
            await CheckCatalogPreviewAsync(Check);
            await CheckEpisodesAsync(window, service, store, Check);
            await CheckDetailsRetryAsync(window, root, client, Check);
        }
        finally
        {
            DesktopMotion.Reduced = reduced;
            // Let the last view release its animation callbacks before the host
            // closes the window and shuts down the XAML dispatcher.
            if (window.Content is FrameworkElement { IsLoaded: true } last)
            {
                var unloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                last.Unloaded += (_, _) => unloaded.TrySetResult();
                window.Content = null;
                await unloaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            else window.Content = null;
        }

        void CheckGradient()
        {
            var gradient = view.SupplementGradient;
            var top = Canvas.GetTop(gradient) - view.Hero.ActualHeight;
            Check(gradient.Visibility == Visibility.Visible && gradient.Parent is Canvas { IsHitTestVisible: false } &&
                gradient.ActualWidth == view.Supplement.ActualWidth && top < 0 &&
                Math.Abs(top + gradient.ActualHeight - view.Supplement.ActualHeight) < 1 &&
                Math.Abs(view.PageScroll.ExtentHeight - view.Hero.ActualHeight - view.Supplement.ActualHeight) < 1,
                $"The gradient overlaps the hero and covers the information section without adding scroll space at {view.Width}");
        }

        async Task WaitForTrimmedSynopsisAsync()
        {
            // WinUI reports trimming after layout, including after collapsing and resizing the synopsis.
            for (var i = 0; i < 50 && view.Expand.Visibility != Visibility.Visible; i++) await Task.Delay(30);
            view.UpdateLayout();
        }

        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            results.Add(label);
        }
    }

    private void CheckMovieLayouts(Action<bool, string> check)
    {
        var cinematic = preferences;
        var hero = Hero.ActualHeight;
        var width = Play.ActualWidth;
        ApplyPreferences(cinematic with { DetailsLayout = DetailsLayout.Compact });
        UpdateLayout();
        check(Hero.ActualHeight < hero && Math.Abs(Hero.MinHeight - PageScroll.ActualHeight * .60) < 1 &&
            Play.ActualWidth >= PlayText.ActualWidth + 28 && Play.ActualWidth < width &&
            Play.ActualHeight == DesignMetrics.Size("CommandHeight"),
            $"Compact movie fits Play to the label and brings credits higher ({Play.ActualWidth}, {Hero.ActualHeight})");
        CheckDetailActions(check);
        CheckTrailerLayout(check);
        ApplyPreferences(cinematic);
        UpdateLayout();
        check(Math.Abs(Hero.ActualHeight - hero) < 1 && Math.Abs(Play.ActualWidth - width) < 1,
            "Reapplying Cinematic restores the original movie layout in place");
    }

    private async Task CheckTitleArtworkAsync(LibraryTitle title, Action<bool, string> check)
    {
        check(Heading.Opacity == 1 && TitleArtwork.SourcePath == null, "Missing logos leave the title visible");
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        CoverSource.AllowCatalogDirectory(assets);
        var reduced = DesktopMotion.Reduced;
        bool animated = false;
        void ObserveLogo(ImageSource? source)
        {
            if (source != null) animated = logoMotion != null;
        }
        try
        {
            DesktopMotion.Reduced = false;
            TitleLogoChanged += ObserveLogo;
            Supplement.Visibility = Visibility.Visible;
            var fallback = ((RadialGradientBrush)PrimaryGlow.Background).GradientStops[0].Color;
            var artwork = title with
            {
                Logo = new Uri(Path.Combine(assets, "Wordmark.png")).AbsoluteUri,
                Background = new Uri(Path.Combine(assets, "Dusk.png")).AbsoluteUri
            };
            ApplyTitle(artwork);
            UpdateLayout();
            double PlayTop() => Play.TransformToVisual(Info).TransformPoint(default).Y;
            var top = PlayTop();
            check(Heading.Opacity == 1 && TitleArtwork.Opacity == 0, "The title stays readable while its logo loads");
            for (var i = 0; i < 100 && TitleArtwork.Picture == null; i++) await Task.Delay(25);
            check(animated == DesktopMotion.EffectsEnabled, "Only a decoded logo starts the title crossfade when motion is enabled");
            for (var i = 0; i < 100 && logoMotion != null; i++) await Task.Delay(25);
            UpdateLayout();
            var contrast = ProfileAppearance.Contrast.HighContrast;
            check(TitleArtwork.Picture != null && TitleArtwork.ActualHeight > 0 && TitleArtwork.Opacity == (contrast ? 0 : 1) &&
                Heading.Text == title.Name && Heading.Opacity == (contrast ? 1 : 0) && Math.Abs(PlayTop() - top) < 1,
                "A decoded logo preserves the heading and playback position");
            bool Tinted() => ((RadialGradientBrush)PrimaryGlow.Background).GradientStops[0].Color != fallback;
            for (var i = 0; i < 100 && !Tinted(); i++) await Task.Delay(25);
            check(Tinted() && SecondaryGlow.Background is RadialGradientBrush,
                "The backdrop replaces the default information gradient with artwork colors");
            Width = 400;
            Height = 390;
            UpdateLayout();
            check(TitleArtwork.ActualWidth <= Info.ActualWidth && TitleArtwork.ActualHeight is > 0 and <= 57,
                "The logo fits the compact Details header");
            PageScroll.ChangeView(null, PageScroll.ScrollableHeight, null, true);
            bool CoversBottom() => PageScroll.VerticalOffset > 0 && PageScroll.ScrollableHeight - PageScroll.VerticalOffset < 1 &&
                Math.Abs(SupplementGradient.TransformToVisual(PageScroll).TransformPoint(new(0, SupplementGradient.ActualHeight)).Y
                    - PageScroll.ViewportHeight) < 1;
            for (var i = 0; i < 100 && !CoversBottom(); i++) await Task.Delay(25);
            check(CoversBottom(), "The gradient reaches the bottom of the viewport when scrolled to the end of Details");
            await CheckOverscrollAsync(check);
            ProfileAppearance.ApplyContrast(_ => Microsoft.UI.Colors.Black);
            check(Heading.Opacity == 1 && TitleArtwork.Opacity == 0, "High contrast uses the text heading");
            check(SupplementGradient.Opacity == 0 && Supplement.Background is SolidColorBrush { Color.A: 255 },
                "High contrast replaces the information gradient with an opaque surface");
            ProfileAppearance.Reset();
            UpdateArtworkVisibility(decoded: true);
            check(logoMotion == null, "Rebinding artwork keeps a visible logo from replaying its entrance");
            ApplyTitle(title with { Logo = new Uri(Path.Combine(assets, "missing-logo.png")).AbsoluteUri });
            await Task.Delay(80);
            check(!Tinted() && SupplementGradient.Opacity == (contrast ? 0 : 1),
                "Removing the backdrop restores the default information gradient");
            check(TitleArtwork.Picture == null && Heading.Opacity == 1 && TitleArtwork.Opacity == 0,
                "An unavailable replacement logo restores the text heading");
            var local = new DetailsView(new(artwork, new(@"C:\local.mp4", title.Name), null), true);
            check(local.TitleArtwork.SourcePath == null && local.Heading.Opacity == 1,
                "Local playback keeps the text heading");
            var poster = title with { Poster = "https://images.metahub.space/poster/medium/tt0000001/img" };
            var derived = new DetailsView(new(poster, null, null), true);
            derived.ApplyTitle(title);
            check(derived.TitleArtwork.SourcePath == "https://images.metahub.space/logo/large/tt0000001/img",
                "Sparse details preserve the logo derived from recognized preview artwork");
            derived.ApplyTitle(title with { ContentId = "tt0000002" });
            check(derived.TitleArtwork.SourcePath == null, "A different title cannot inherit the preview logo");
        }
        finally
        {
            TitleLogoChanged -= ObserveLogo;
            DesktopMotion.Reduced = reduced;
            ProfileAppearance.Reset();
            CoverSource.AllowCatalogDirectory(null);
        }
    }

    private async Task CheckOverscrollAsync(Action<bool, string> check)
    {
        // ChangeView clamps at the end. Drive the same compositor expressions with a simulated pull and release.
        var page = ElementCompositionPreview.GetElementVisual(PageScroll).Compositor.CreatePropertySet();
        var limit = (float)PageScroll.ScrollableHeight;
        page.InsertVector3("Translation", new(0, -limit, 0));
        FollowPage(page);
        try
        {
            foreach (var pull in new[] { 120, 40, 0 })
            {
                page.InsertVector3("Translation", new(0, -limit - pull, 0));
                bool Aligned()
                {
                    var bounds = SupplementGradient.TransformToVisual(PageScroll).TransformBounds(
                        new(0, 0, SupplementGradient.ActualWidth, SupplementGradient.ActualHeight));
                    return Math.Abs(bounds.Bottom - PageScroll.ViewportHeight) < 1 &&
                        Math.Abs(bounds.Height - SupplementGradient.ActualHeight - pull) < 1;
                }
                for (var i = 0; i < 100 && !Aligned(); i++) await Task.Delay(25);
                check(Aligned(), $"The gradient covers the bottom during a {pull} pixel pull and release");
            }
        }
        finally
        {
            FollowPage(ElementCompositionPreview.GetScrollViewerManipulationPropertySet(PageScroll));
        }
    }

    private static async Task CheckCatalogPreviewAsync(Action<bool, string> check)
    {
        var saved = new LibraryTitle("tt123", "series", "Saved show") { ImdbRating = 8.4f };
        var cached = saved with
        {
            Name = "Catalog name", Genres = ["Drama"], ReleaseInfo = "2026–", Runtime = "45", Description = "Cached overview",
            Logo = "https://catalog.test/logo.png"
        };
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var library = new BrowseLibrary(new(new JsonLocalLibraryStore(root)),
            new(new JsonPlaybackProgressStore(root), TimeProvider.System), 1);
        var collection = new SavedLibraryService(new ProtectedLibraryStore(root, b => b, b => b), 1, TimeProvider.System);
        using var provider = new AddonStreamProvider();
        var catalog = new ProfileCatalog(new(provider), new PreviewCatalog(cached));
        await catalog.RestoreAsync();
        var entry = (await library.LoadProfileAsync(catalog, collection, new[] { saved }, default)).Single();
        var view = new DetailsView(entry, true);
        check(view.Heading.Text == saved.Name && view.TitleArtwork.SourcePath == cached.Logo && view.Synopsis.Text == cached.Description &&
            view.Genres.Text == "Drama" && view.Metadata.Text.Contains("2026") && view.Metadata.Text.Contains("45m"),
            "Details shows cached catalog fields before a provider responds");

        view.ApplyTitle(saved with { Runtime = "52", Description = "Fresh overview" });
        check(view.Synopsis.Text == "Fresh overview" && view.TitleArtwork.SourcePath == cached.Logo && view.Genres.Text == "Drama" &&
            view.Metadata.Text.Contains("2026") && view.Metadata.Text.Contains("52m") && ReferenceEquals(view.Entry.Title, saved),
            "Sparse details override only supplied fields and preserve the saved title");
    }

    private sealed class PreviewCatalog(LibraryTitle cached) : IProfileCatalogStore
    {
        public Task<SavedCatalog?> ReadAsync(CancellationToken ct) =>
            Task.FromResult<SavedCatalog?>(new("https://catalog.test/manifest.json", new[] { cached }));
        public Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct) => throw new NotSupportedException();
    }
}
