using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Catalog;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private async Task CheckDiscoveryAsync(ProfileServices profile, TextBox query, Action<bool, string> check)
    {
        DesktopMotion.Reduced = true;
        double Top(FrameworkElement element) => element.TransformToVisual(Feed).TransformPoint(default).Y;
        UpdateLayout();
        var heading = Top(Heading);
        var details = Top(ViewDetails);
        var featured = model.Featured!;
        featured.ShowDetails(featured.Entry.Title with
        {
            Status = "Completed", ImdbRating = 8.4f, Description = string.Concat(Enumerable.Repeat("Long description. ", 24))
        });
        UpdateLayout();
        check(Synopsis.ActualHeight > 0 && Math.Abs(Top(Heading) - heading) < 1 && Math.Abs(Top(ViewDetails) - details) < 1,
            "Late status, rating and description leave the featured title and action in place");
        double Left(FrameworkElement element) => element.TransformToVisual(FeatureExtras).TransformPoint(default).X;
        static string? Score(FrameworkElement row) => (DialogPresentation.Part(row, "RatingValue") as TextBlock)?.Text;
        void CheckBadgeSpacing(string expected)
        {
            var gap = Left(FeatureScore) - Left(FeatureStatus) - FeatureStatus.ActualWidth;
            check(FeatureStatus.ActualWidth > 0 && FeatureScore.ActualWidth > 0 && Score(FeatureScore) == expected &&
                Math.Abs(gap - DesignMetrics.Size("SpaceM")) < 1,
                $"Completed and IMDb {expected} have a medium gap at {Width} wide ({gap:0.#})");
        }
        CheckBadgeSpacing("8.4");
        await CheckHomeLayoutsAsync(profile, check);

        Width = 600;
        Height = 560;
        UpdateLayout();
        var firstShelf = Top(Shelves);
        var hadPager = CompactPager.Visibility == Visibility.Visible;
        var original = model.Shelf;
        var title = original[0].Entry.Title;
        void ShowTitle(string type, string? status, float? rating)
        {
            var single = title with { ContentType = type, Status = status, ImdbRating = rating };
            model.SetFeaturedFixture(new[] { new TitleCard(original[0].Entry with { Title = single }) });
            UpdateLayout();
        }
        ShowTitle("movie", "Completed", null);
        check(FeatureScore.Visibility == Visibility.Collapsed && FeatureStatus.ActualWidth > 0 && Math.Abs(Left(FeatureStatus)) < 1,
            "An unrated Completed title hides the previous IMDb badge and keeps its status aligned");
        var completed = model.Featured!;
        completed.ShowCritics(new(82, "m/fixture", null));
        UpdateLayout();
        var critics = (TomatometerBadge)DialogPresentation.Part(FeatureScore, "CriticScore")!;
        var link = (HyperlinkButton)DialogPresentation.Part(critics, "SourceLink")!;
        check(critics.ActualWidth > 0 && Math.Abs(Left(critics) - Left(FeatureScore)) < 1 &&
            link.NavigateUri.AbsoluteUri == "https://www.rottentomatoes.com/m/fixture" &&
            AutomationProperties.GetName(link).Contains("82%"),
            "Rotten Tomatoes links to the selected title and leaves no empty IMDb space");
        completed.ShowDetails(completed.Entry.Title with { ImdbRating = 6.2f });
        UpdateLayout();
        CheckBadgeSpacing("6.2");
        var imdb = (TextBlock)DialogPresentation.Part(FeatureScore, "RatingValue")!;
        check(Math.Abs(Left(critics) - Left(imdb) - imdb.ActualWidth - DesignMetrics.Size("SpaceM")) < 1,
            "Rotten Tomatoes and IMDb stay separated when a score arrives late");
        ShowTitle("series", null, 7.1f);
        check(critics.Visibility == Visibility.Collapsed && link.NavigateUri == null,
            "Switching titles clears the previous Tomatometer and its link");
        check(FeatureStatus.Visibility == Visibility.Collapsed && FeatureScore.ActualWidth > 0 && Math.Abs(Left(FeatureScore)) < 1 &&
            Score(FeatureScore) == "7.1", "A standalone IMDb badge reads the new series rating and aligns with the metadata");
        ShowTitle("movie", null, 6.3f);
        check(FeatureScore.Visibility == Visibility.Collapsed && Score(FeatureMetadata) == "6.3",
            "A movie without a status shows its own IMDb rating inline");
        model.SetFeaturedFixture(new[] { original[0] });
        UpdateLayout();
        CheckBadgeSpacing("8.4");
        check(hadPager && CompactPager.Visibility == Visibility.Collapsed && Math.Abs(Top(Shelves) - firstShelf) < 1,
            "A single catalog result and multiple compact pages use the same hero height");
        // The catalog fixtures themselves are read-only. Use an editable copy to exercise both actions.
        check(!SaveFeature.IsEnabled && SaveFeature.Foreground == Brush("MutedText"),
            "A read-only featured bookmark stays visible on the disabled button");
        var editable = original[0].Entry with { Title = original[0].Entry.Title with { } };
        var buttonSize = SaveFeature.ActualSize;
        foreach (var inLibrary in new[] { true, false })
        {
            model.SetFeaturedFixture(new[] { new TitleCard(editable with { InLibrary = inLibrary }) });
            UpdateLayout();
            var command = UiStrings.Current[inLibrary ? LabelKey.HeroRemoveFromLibrary : LabelKey.HeroAddToLibrary];
            check(SaveFeature.IsEnabled && SaveFeature.ActualSize == buttonSize &&
                ReferenceEquals(FeaturedLibraryIcon.Template, App.Current.Resources[inLibrary ? "SavedSymbol" : "AddToLibrarySymbol"]) &&
                SaveFeature.Foreground == Brush(inLibrary ? "CinematicInk" : "PrimaryText") &&
                (SaveFeature.Background == Brush("CinematicAccent")) == inLibrary &&
                AutomationProperties.GetName(SaveFeature) == command && ToolTipService.GetToolTip(SaveFeature) as string == command &&
                AutomationProperties.GetItemStatus(SaveFeature) == (inLibrary ? UiStrings.Current[LabelKey.ActionSaved] : ""),
                $"The featured library icon, tooltip and accessible name agree for {command}");
        }
        model.SetFeaturedFixture(original);

        Width = FullPagerWidth + (model.Settings.Current.DesktopNavigation == DesktopNavigationLayout.Sidebar ? SidebarWidth : 0) - 1;
        UpdateLayout();
        var action = Top(ViewDetails);
        firstShelf = Top(Shelves);
        hadPager = CompactPager.Visibility == Visibility.Visible;
        Width += 2;
        UpdateLayout();
        check(hadPager && Dots.Visibility == Visibility.Visible && Math.Abs(Top(ViewDetails) - action) < 3 &&
            Math.Abs(Top(Shelves) - firstShelf) < 3, "Changing pager layouts keeps the action and shelves in place");

        Width = 600;
        Height = 300;
        UpdateLayout();
        Feed.ChangeView(null, Hero.ActualHeight + 24, null, true);
        await Task.Delay(160);
        var saved = Top(SavedSection);
        check(Math.Abs(saved) < 16, "The saved shelf is at the top of the viewport");
        foreach (var visibility in new[] { Visibility.Visible, Visibility.Collapsed })
        {
            RecentSection.Visibility = visibility;
            UpdateLayout();
            await Task.Delay(160);
            check(Math.Abs(Top(SavedSection) - saved) < 1,
                $"Continue Watching ({visibility}) preserves the visible shelf near the end of the feed");
        }
        Feed.ChangeView(null, 0, null, true);
        await Task.Delay(100);

        Width = 541;
        Height = 339;
        UpdateLayout();
        StepFeatured(FeaturedNext, new());
        check(CompactPager.Visibility == Visibility.Visible && model.SelectedIndex == 1 && rotation == null &&
            CompactProgress.Visibility == Visibility.Collapsed &&
            CompactPager.TransformToVisual(this).TransformPoint(default).Y + CompactPager.ActualHeight <= Height,
            "A compact window can advance the featured title without motion");
        StepFeatured(FeaturedPrevious, new());
        check(model.SelectedIndex == 0, "Compact Previous restores the first title");
        DesignGallery.CheckHovers(PagerSurface, "Compact featured pager", check);

        await CollectionDialog.CheckDraftAsync(XamlRoot, model, check);
        model.ProjectCollections();
        await profile.Settings.SaveAsync(new(RecentSearchesEnabled: true, Filter: LibraryFilter.Watched));
        await profile.Settings.RecordSearchAsync("Title 1", true);
        model.ApplySettings();
        ShowPage(SearchTab);
        foreach (var width in new[] { 320, 386, 540, 640, 960, 1280 })
        {
            Width = width;
            UpdateLayout();
            await Task.Delay(60);
            UpdateLayout();
            var panel = (ItemsWrapGrid)ResultGrid.ItemsPanelRoot;
            var columns = (int)((ResultGrid.ActualWidth - 4) / panel.ItemWidth);
            check(columns >= 2 && (width != 540 || columns == 3) && (width != 386 || columns == 2) &&
                ResultGrid.ActualWidth - columns * panel.ItemWidth <= columns + 4 &&
                Math.Abs(panel.ItemHeight - 73 - (panel.ItemWidth - 16) * 1.5) <= 1,
                $"Discover fills {width} with {columns} complete poster columns");
        }
        await CheckCatalogFilterAsync(check);
        DesignGallery.CheckHovers(Library, "Discover", check);
        foreach (var size in new[] { (541, 339), (541, 397), (376, 339) })
        {
            Width = size.Item1;
            Height = size.Item2;
            UpdateLayout();
            check(ResultGrid.ActualHeight > 100 && query.ActualHeight > 0 && RecentQueries.Visibility == Visibility.Visible &&
                ToggleFilters.Visibility == Visibility.Visible, $"Search keeps its query and poster viewport at {size}");
            await OpenFiltersAsync();
            check(FilterBar.Visibility == Visibility.Visible && FilterBar.Orientation == Orientation.Vertical &&
                Genres.ActualWidth > 0 && Genres.ActualWidth <= ResultGrid.ActualWidth, "Compact filters fit the grid");
            if (Width == 376) DesignGallery.CheckHovers(Library, "Compact Discover filters", check);
            ShowFilters(ToggleFilters, new());
            ResultGrid.ScrollIntoView(model.Results[0], ScrollIntoViewAlignment.Leading);
            await Task.Delay(80);
            UpdateLayout();
            check(ResultGrid.ContainerFromIndex(0) is GridViewItem tile &&
                tile.TransformToVisual(ResultGrid).TransformPoint(default).Y < ResultGrid.ActualHeight,
                "Scrolling past tools reveals a real poster");
        }
        query.Text = "Folder only";
        await Task.Delay(80);
        check(model.Results.Count == 1 && model.Results[0].Name == "Folder only" &&
            model.SearchScope == UiStrings.Current[LabelKey.WindowsLocalResults], "Local search includes folder-only titles");
        ShowPage(LibraryTab);
        UpdateLayout();
        check(model.Results.Count == 0 && ShowAll.Visibility == Visibility.Visible, "A hidden library has a reset");
        DesignGallery.CheckHovers(Library, "Empty Library", check);
        ResetFilter(ShowAll, new());
        for (var i = 0; i < 100 && !ShowAll.IsEnabled; i++) await Task.Delay(20);
        check(model.Results.Count == 4 && profile.Settings.Current.Filter == LibraryFilter.All &&
            ShowAll.Visibility == Visibility.Collapsed, "Resetting the watched filter restores saved titles");
        query.Text = "Title 2";
        await Task.Delay(80);
        check(model.Results.Count == 1 && model.Results[0].Name == "Title 2" && RecentQueries.Visibility == Visibility.Collapsed,
            "Library filters saved titles without showing catalog search history");
        query.Text = "Folder only";
        await Task.Delay(80);
        check(model.Results.Count == 0, "Library excludes titles found only in Discovery");
        query.Text = "";
        await Task.Delay(80);
        check(model.Results.Count == 4, "Clearing Library search restores all saved titles");
        await CheckLibraryAsync(query, check);
        await profile.Saved.AddAsync(new("first", "radio", "First"));
        await profile.Saved.AddAsync(new("second", "channel", "Second"));
        await model.ReloadAsync();
        check(model.Entries.Where(entry => entry.Title.CatalogType() == null).Count() == 2 &&
            model.Entries.All(entry => model.Find(entry)?.Title.ContentId == entry.Title.ContentId),
            "Unsupported saved titles resolve by their own identity");

        Width = 1268;
        Height = 814;
        ShowPage(HomeTab);
        model.ShowLocalFixture();
        UpdateLayout();
        bool started = false;
        ResumeRequested += entry => started = entry.File != null && entry.CanResume;
        PlayFeatured(FeaturedActions, new());
        check(Hero.ActualHeight < 400 && started && model.Featured!.Metadata.Contains("02:30", StringComparison.Ordinal) &&
            model.Featured.PlayAction.Contains("00:15", StringComparison.Ordinal),
            "An uncached local video has a compact, playable resume action and duration");
        var play = Top(PlayFeature);
        var shelf = Top(Shelves);
        foreach (var ready in new[] { true, false })
        {
            ShowHeroImage(ready);
            UpdateLayout();
            check(Math.Abs(Top(PlayFeature) - play) < 1 && Math.Abs(Top(Shelves) - shelf) < 1,
                $"Local thumbnail availability ({ready}) keeps Resume and the first shelf stationary");
        }
        Width = 376;
        Height = 291;
        UpdateLayout();
        var playTop = PlayFeature.TransformToVisual(this).TransformPoint(default).Y;
        check(playTop > Navigation.ActualHeight + Navigation.Margin.Top && playTop + PlayFeature.ActualHeight <= Height,
            "Local resume stays below navigation and above the fold in a short snapped window");
        DesktopMotion.Reduced = false;
    }

    private async Task CheckHomeLayoutsAsync(ProfileServices profile, Action<bool, string> check)
    {
        var original = profile.Settings.Current;
        var featured = model.Featured;
        var shelf = SavedSection.Children.OfType<GridView>().Single();
        var previousHeight = double.PositiveInfinity;
        var previousWidth = double.PositiveInfinity;
        void CheckActionSpacing()
        {
            double Left(FrameworkElement button) => button.TransformToVisual(FeatureTools).TransformPoint(default).X;
            var size = DesignMetrics.Size("CommandHeight");
            var gap = Math.Abs(Left(ViewDetails) - Left(SaveFeature)) - SaveFeature.ActualWidth;
            check(SaveFeature.ActualWidth == size && SaveFeature.ActualHeight == size && ViewDetails.ActualSize == SaveFeature.ActualSize &&
                Math.Abs(gap - DesignMetrics.Size("SpaceS")) < 1,
                $"Library and Info keep full-size targets with a small gap at {Width} wide ({gap:0.#})");
        }
        foreach (var layout in new[] { HomeLayout.Cinematic, HomeLayout.Balanced, HomeLayout.Compact })
        {
            double Top(FrameworkElement element) => element.TransformToVisual(Hero).TransformPoint(default).Y;
            Width = 1200;
            Height = 780;
            await profile.Settings.SaveAsync(original with { HomeLayout = layout });
            model.ApplySettings();
            UpdateLayout();
            CheckActionSpacing();
            var poster = (FrameworkElement)((GridViewItem)shelf.ContainerFromIndex(0)).ContentTemplateRoot;
            check(model.Featured == featured && Hero.ActualHeight < previousHeight - 72 &&
                poster.ActualWidth < previousWidth && poster.ActualHeight <= shelf.ActualHeight &&
                Synopsis.ActualHeight > 0 && ViewDetails.ActualHeight > 0,
                $"{layout} applies immediately to the banner and posters without changing the featured title");
            previousHeight = Hero.ActualHeight;
            previousWidth = poster.ActualWidth;

            if (layout == HomeLayout.Cinematic)
            {
                var available = Front.ActualWidth - (UsesSidebar ? SidebarWidth : 0);
                check(Hero.ActualHeight / Front.ActualHeight is >= .67 and <= .69 &&
                    Top(shelf) < Front.ActualHeight && HeroInfo.MaxWidth / available is >= .44 and <= .46 &&
                    Synopsis.MaxLines == 2 && FeatureExtras.ActualHeight < 4 * Synopsis.LineHeight,
                    "Cinematic keeps the first shelf heading visible and the summary in the lower left");
                // Measure horizontal coverage of a 16:9 backdrop after scaling to fill the artwork.
                var coverage = Artwork.ActualWidth / (Artwork.ActualHeight * 16 / 9);
                check(coverage >= .88 && ArtworkTopShade.ActualHeight <= 100 && ArtworkFade.ActualHeight <= 260,
                    $"Cinematic preserves at least 88% of the photo width through the shelf fade ({coverage:P1})");
            }

            Width = 541;
            Height = 339;
            UpdateLayout();
            CheckActionSpacing();
            check(Top(Heading) >= HeaderHeight && Top(ViewDetails) + ViewDetails.ActualHeight <= Top(CompactPager) &&
                Top(CompactPager) + CompactPager.ActualHeight <= Height,
                $"{layout} keeps title, actions and the pager clear of one another at snapped size");
        }
        await profile.Settings.SaveAsync(original);
        model.ApplySettings();
    }

    private async Task CheckCatalogFilterAsync(Action<bool, string> check)
    {
        static CatalogRow Source(string type, string name, string host = "first.test") =>
            new(new($"https://{host}/private/manifest.json?token=secret", new(type, name, false) { Name = name }),
                (LibraryTitle[])[new($"{host}-{type}-{name}", type, $"{type} {name}")]);

        var previous = model.Catalogs;
        var sources = new[] { Source("movie", "Popular"), Source("series", "Popular"), Source("movie", "Featured"),
            Source("series", "Featured"), Source("movie", "Featured", "second.test") };
        var rows = CatalogShelf.Create(sources).Values.ToArray();
        var movies = UiStrings.Current[LabelKey.MediaMovies];
        var series = UiStrings.Current[LabelKey.MediaSeries];
        var headings = new[] { $"Popular · {movies}", $"Popular · {series}", $"Featured · {movies} · first.test",
            $"Featured · {series}", $"Featured · {movies} · second.test" };
        check(rows.Select(s => s.Heading).SequenceEqual(headings) && rows.Select(s => s.Row).SequenceEqual(sources),
            "Home distinguishes movie and series shelves in provider order before loading their pages");
        foreach (var shelf in rows) shelf.Render();
        var other = CatalogShelf.Create(new[] { Source("movie", "Staff picks"), Source("movie", ""),
            Source("movie", "", "first.test/alternate"), Source("series", " ") }).Values;
        check(other.Select(s => s.Heading).SequenceEqual(new[] { "Staff picks", $"{movies} · first.test",
            $"{movies} · first.test (2)", series }),
            "Unique provider names survive and unnamed shelves on one host keep private manifest data hidden");
        model.SetCatalogFixture(rows);
        UpdateLayout();
        var options = Providers.Items.Select(item => item.ToString()).ToArray();
        check(options.Distinct().Count() == 6 && options.Skip(1).SequenceEqual(headings) &&
            rows.Select(s => s.Heading).SequenceEqual(headings),
            "Home and Discover keep identical, distinct catalog labels after loading");

        Providers.SelectedIndex = rows.Length;
        Providers.IsDropDownOpen = true;
        await Task.Delay(120);
        // GetChildren can look correct even when NextSibling returns the same Popular
        // item indefinitely. Bound the walk so a regression fails instead of hanging.
        var peer = FrameworkElementAutomationPeer.CreatePeerForElement(Providers);
        var child = peer.Navigate(AutomationNavigationDirection.FirstChild) as AutomationPeer;
        var names = new List<string>();
        while (child != null && names.Count < options.Length)
        {
            names.Add(child.GetName());
            child = child.Navigate(AutomationNavigationDirection.NextSibling) as AutomationPeer;
        }
        check(names.SequenceEqual(options) && (child == null || !names.Contains(child.GetName())),
            "Accessibility navigation visits each catalog once without cycling on a duplicate name");

        var source = Providers.ItemsSource;
        model.ProjectCollections();
        await Task.Delay(80);
        check(Providers.IsDropDownOpen && ReferenceEquals(Providers.ItemsSource, source) &&
              Providers.SelectedIndex == rows.Length && ReferenceEquals(model.Results, rows[^1].Items),
            "An open Catalog dropdown keeps the selected provider through a background refresh");
        Providers.IsDropDownOpen = false;
        Height = 740;
        UpdateLayout();
        double PosterTop() => ((GridViewItem)ResultGrid.ContainerFromIndex(0)).TransformToVisual(ResultGrid).TransformPoint(default).Y;
        var top = PosterTop();
        check(PageRetry.Visibility == Visibility.Collapsed && !PageProgress.IsActive,
            "Discover keeps the paging footer hidden until a page is loading or needs a retry");
        PageProgress.Visibility = Visibility.Visible;
        UpdateLayout();
        check(Math.Abs(PosterTop() - top) < 1, "Page progress keeps the first poster in place");
        PageProgress.Visibility = Visibility.Collapsed;
        UpdateLayout();
        check(Math.Abs(PosterTop() - top) < 1, "Removing page progress leaves the results in place");
        ApplyFilters();
        Height = 339;
        for (int i = 0; i < rows.Length; i++)
        {
            Providers.SelectedIndex = i + 1;
            UpdateLayout();
            check(ReferenceEquals(model.Results, rows[i].Items), $"Catalog choice {i + 1} displays its own shelf");
        }
        model.SetCatalogFixture(previous);
        check(Providers.SelectedIndex == 0 && selectedCatalog == null && PageRetry.Visibility == Visibility.Collapsed,
            "Removing the selected shelf restores all catalogs and hides paging");
    }

    private async Task OpenFiltersAsync()
    {
        // StartBringIntoView is queued. A synchronous UpdateLayout can leave the
        // header moving between the hover test's before and after measurements.
        var viewport = ScrollPaging.Viewport(ResultGrid)!;
        var requested = false;
        var scrolling = false;
        void Requested(UIElement sender, BringIntoViewRequestedEventArgs args) => requested |= args.TargetElement == FilterBar;
        void Scrolled(object? sender, ScrollViewerViewChangedEventArgs args) => scrolling = args.IsIntermediate;
        FilterBar.BringIntoViewRequested += Requested;
        viewport.ViewChanged += Scrolled;
        try
        {
            ShowFilters(ToggleFilters, new());
            UpdateLayout();
            var origin = Kinds.TransformToVisual(null).TransformPoint(default);
            var stable = 0;
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(20);
                UpdateLayout();
                var current = Kinds.TransformToVisual(null).TransformPoint(default);
                stable = requested && !scrolling && current.Equals(origin) ? stable + 1 : 0;
                if (stable >= 3) return;
                origin = current;
            }
            throw new TimeoutException("Discover filters did not settle after scrolling into view.");
        }
        finally
        {
            FilterBar.BringIntoViewRequested -= Requested;
            viewport.ViewChanged -= Scrolled;
        }
    }

    private async Task CheckLibraryAsync(TextBox query, Action<bool, string> check)
    {
        async Task InvokeTool(string name)
        {
            var peer = new ButtonAutomationPeer((Button)LibraryTools.FindName(name));
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(100);
            UpdateLayout();
        }

        Width = 1024;
        Height = 680;
        UpdateLayout();
        await InvokeTool("Series");
        DesignGallery.CheckHovers(Library, "Library", check);
        check(model.Results.Single().Name == "Title 4" && model.LibraryCount == 4,
            "Series keeps the full library count independent of displayed titles");
        await InvokeTool("Movies");
        model.FilterLibrary(model.LibraryKind, "Drama");
        check(model.Results.Single().Name == "Title 2" && model.LibraryGenres.Count == 2,
            "Movie and genre filters combine without hiding available genres");
        query.Text = "Title 1";
        await Task.Delay(80);
        check(LibraryEmpty.Visibility == Visibility.Visible && ShowAll.Visibility == Visibility.Visible,
            "A search with no matches offers to clear the active filters");
        ResetFilter(ShowAll, new());
        await Task.Delay(100);
        check(query.Text == "" && model.Results.Count == 4, "All titles restores the query and both local filters");
        var current = model.CurrentLibrary;
        var committed = ResultGrid.ItemsSource;
        async Task CheckPreview(string trigger, int index, int choices, string? first)
        {
            var button = (Button)LibraryTools.FindName(trigger);
            var menu = (MenuFlyout)button.Flyout;
            menu.ShowAt(button);
            try
            {
                for (var i = 0; i < 80 && (!menu.IsOpen || menu.Items.Count == 0 || !menu.Items[0].IsLoaded); i++)
                    await Task.Delay(25);
                var rows = menu.Items.OfType<ToggleMenuFlyoutItem>().ToArray();
                check(rows.Length == choices && rows.Count(item => item.IsChecked) == 1 &&
                    rows.All(item => item.ActualHeight >= 56 && DialogPresentation.Part(item, "CheckGlyph")?.Opacity == (item.IsChecked ? 1 : 0)),
                    $"Library {trigger} uses one checked poster row");
                var row = rows[index];
                DesignGallery.CheckHover(row, $"Library {trigger} choice", check);
                row.Focus(FocusState.Keyboard);
                bool ExpectedPreview() => LibraryPreviewLayer.Visibility == Visibility.Visible &&
                    (first == null ? PreviewEmpty.Visibility == Visibility.Visible :
                        LibraryPreviewGrid.Items.FirstOrDefault() is TitleCard card && card.Name == first);
                for (var i = 0; i < 80 && !ExpectedPreview(); i++) await Task.Delay(25);
                check(ExpectedPreview() && model.CurrentLibrary == current && ReferenceEquals(ResultGrid.ItemsSource, committed),
                    $"Keyboard focus previews Library {trigger} without changing the query or saving a preference");
            }
            finally { menu.Hide(); }
            for (var i = 0; i < 80 && (menu.IsOpen || LibraryPreviewLayer.Visibility != Visibility.Collapsed); i++)
                await Task.Delay(25);
            check(!menu.IsOpen && LibraryPreviewLayer.Visibility == Visibility.Collapsed &&
                LibraryPreviewGrid.ItemsSource == null && model.CurrentLibrary == current && ReferenceEquals(ResultGrid.ItemsSource, committed),
                $"Dismissing Library {trigger} releases the preview and restores the original results");
        }
        await CheckPreview("Sort", 4, 5, "Title 4");
        await CheckPreview("Filter", 1, 3, null);
        var sort = (Button)LibraryTools.FindName("Sort");
        var orderMenu = (MenuFlyout)sort.Flyout;
        orderMenu.ShowAt(sort);
        try
        {
            for (var i = 0; i < 80 && (!orderMenu.IsOpen || orderMenu.Items.Count == 0); i++) await Task.Delay(25);
            new MenuFlyoutItemAutomationPeer((MenuFlyoutItem)orderMenu.Items[4]).Invoke();
            for (var i = 0; i < 80 && (!sort.IsEnabled || model.Settings.Current.Sort != LibrarySort.TitleDescending); i++)
                await Task.Delay(25);
        }
        finally { orderMenu.Hide(); }
        check(model.Settings.Current.Sort == LibrarySort.TitleDescending && model.Results[0].Name == "Title 4",
            "Invoking the poster choice commits the same order shown in the preview");
        await LibraryTools.SaveAsync(model.Settings.Current.Sort, LibraryFilter.Unwatched);
        check(model.Settings.Current.Sort == LibrarySort.TitleDescending && model.Results[0].Name == "Title 4",
            "The library uses the same saved order as Settings");
        var summary = (Grid)LibraryTools.FindName("CompactSummary");
        var values = (TextBlock)LibraryTools.FindName("ActiveChoices");
        Width = 1280;
        UpdateLayout();
        check(summary.Visibility == Visibility.Collapsed, "Full-size Library keeps values in the menu buttons");
        await InvokeTool("ListMode");
        DesignGallery.CheckHovers(Library, "Library list view", check);
        check(ResultGrid.ItemsPanelRoot is ItemsStackPanel && ResultGrid.ContainerFromIndex(0) is GridViewItem row &&
            row.ActualWidth > ResultGrid.ActualWidth * .9, "List view gives each title a full row");
        await InvokeTool("GridMode");
        Width = 376;
        UpdateLayout();
        await Task.Delay(100);
        check(ResultGrid.ContainerFromIndex(1) is GridViewItem second && second.ActualWidth <= ResultGrid.ActualWidth / 2 &&
            ((Button)LibraryTools.FindName("Kind")).Visibility == Visibility.Visible,
            "A compact window fits two posters and keeps the type picker accessible");
        DesignGallery.CheckHovers(LibraryTools, "Compact Library", check);
        current = model.CurrentLibrary;
        committed = ResultGrid.ItemsSource;
        await CheckPreview("Kind", 1, 3, "Title 3");
        Width = 420;
        UpdateLayout();
        await Task.Delay(100);
        var ui = UiStrings.Current;
        check(summary.Visibility == Visibility.Visible && values.ActualWidth > 0 &&
            values.Text == $"{ui[LabelKey.LibraryWatchedFilterUnwatched]} · {ui[LabelKey.LibrarySortTitleDesc]}" &&
            ResultGrid.ContainerFromIndex(0) is GridViewItem firstPoster &&
            firstPoster.TransformToVisual(ResultGrid).TransformPoint(default).Y < ResultGrid.ActualHeight,
            "At 420, Library shows the active filter and order above a reachable first poster");
        model.FilterLibrary("series", "Drama");
        ShowPage(SearchTab);
        query.Text = "Title 1";
        await Task.Delay(100);
        check(model.Results.Single().Name == "Title 1", "Discover ignores Library type and genre");
        ShowPage(LibraryTab);
        check(model.Results.Single().Name == "Title 4", "Returning to Library restores its filters");
        check(values.Text.Contains("Drama"), "The compact summary includes the active genre");
        await InvokeTool("ClearChoices");
        for (var i = 0; i < 80 && summary.Visibility == Visibility.Visible; i++) await Task.Delay(25);
        check(model.CurrentLibrary == new LibraryPreview(LibrarySort.Default, LibraryFilter.All, "series", null) &&
            summary.Visibility == Visibility.Collapsed, "Clear resets status, genre and sort while keeping the type picker");
        model.FilterLibrary(null, null);
    }
}

internal sealed partial class HomeViewModel
{
    internal void SetFeaturedFixture(IReadOnlyList<TitleCard> cards)
    {
        Shelf = cards;
        Select(0);
    }

    internal void SetCatalogFixture(IReadOnlyList<CatalogShelf> shelves)
    {
        Catalogs = shelves;
        CatalogFiltersChanged?.Invoke();
    }

    internal void ShowLocalFixture()
    {
        var video = new LocalVideo(@"C:\fixture\sample.mp4", "Sample");
        var progress = new PlaybackProgress(new(1, video.Path, video.Path, video.Title), video.Path, 15000, 150000, 1, false);
        entries = (LibraryEntry[])[new(new LibraryTitle(video.Path, "local", video.Title), video, progress)];
        Shelf = Cards(entries);
        Select(0);
        ApplySettings();
    }
}

public sealed partial class CollectionDialog
{
    internal static async Task CheckDraftAsync(XamlRoot root, HomeViewModel model, Action<bool, string> check)
    {
        var editor = model.Collections;
        var dialog = new CollectionDialog(editor, model);
        dialog.GroupName.Text = "Weekend films";
        await dialog.SaveDraftAsync();
        await editor.LoadAsync(model.Lifetime);
        dialog = new CollectionDialog(editor, model) { XamlRoot = root };
        check(dialog.Group?.Name == "Weekend films" && dialog.Groups.Items.Count == 1 &&
            !((Button)dialog.GroupActions.Children[0]).IsEnabled, "Save creates a pending collection exactly once");
        dialog.FolderName.Text = "Saturday";
        dialog.AddFolder();
        dialog.Replace(dialog.Folder! with { Items = [new("folder", "movie", "Folder only")] });
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Opened += (_, _) => opened.TrySetResult();
        var showing = dialog.ShowDismissibleAsync();
        try
        {
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
            DesignGallery.CheckHovers(dialog, "Collection editor", check);
        }
        finally
        {
            dialog.Hide();
            await showing;
        }
        await dialog.SaveDraftAsync();
        check(editor.Current.Collections.Single().Folders.Count(folder => folder.Name == "Saturday") == 1,
            "Creating a folder followed by Save keeps one copy");
    }
}
