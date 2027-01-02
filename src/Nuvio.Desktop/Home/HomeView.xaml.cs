using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Accounts;
using Nuvio.Application.Details;
using Nuvio.Application.Library;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;
using Windows.System;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView : UserControl, IBackTarget, ITitleBarSearch
{
    private readonly double pagerHeight = DesignMetrics.Size("CommandHeight");
    private bool readingPager;
    private readonly HomeViewModel model;
    internal ProfileButton Avatar { get; }
    internal event Action? SearchFocusRequested;
    public string SearchPlaceholder => UiStrings.Current[active == LibraryTab
        ? LabelKey.WindowsSearchLibrary : LabelKey.WindowsSearchPlaceholder];
    public string SearchText => model.SearchText;
    private readonly WindowsSettingsPicker settingsPicker;
    private CompositionPropertySet? feedMotion;
    private double artworkOverlap;
    private Task<ContentDialogResult>? openDialog;

    internal Task DialogClosed => openDialog ?? Task.CompletedTask;

    internal async Task<ContentDialogResult> ShowProfileDialogAsync(ContentDialog dialog)
    {
        if (model.Lifetime.IsCancellationRequested || openDialog != null) return ContentDialogResult.None;

        // Hide starts a transition. Keep the XAML root alive until WinUI has finished detaching the popup.
        using var closing = model.Lifetime.Register(dialog.Hide);
        openDialog = dialog.ShowDismissibleAsync();
        try { return await openDialog; }
        finally { openDialog = null; }
    }
    private bool settingsOpen;
    private bool reading;
    private bool covered;
    private Button active = null!;
    public event Action<LibraryEntry>? DetailsRequested;
    public event Action<LibraryEntry>? ContinueRequested;
    internal event Action<LibraryEntry>? SaveRequested;
    public event Action? OpenRequested;
    public event Action? PluginsRequested;
    internal void OpenPlugins(object sender, RoutedEventArgs args) => PluginsRequested?.Invoke();
    public event Action? PartyRequested;
    internal void EnableParty()
    {
        Avatar.EnableParty();
        partyAvailable = true;
        configuredOrder = null;
        LayoutNavigation();
    }
    internal void OpenParty(object sender, RoutedEventArgs args) => PartyRequested?.Invoke();
    public event Action? ServersRequested;
    internal void OpenServers(object sender, RoutedEventArgs args) => ServersRequested?.Invoke();
    public event Action? CloudRequested;
    internal void OpenCloud(object sender, RoutedEventArgs args) => CloudRequested?.Invoke();
    public event Action? CalendarRequested;
    internal void OpenCalendar(object sender, RoutedEventArgs args) => CalendarRequested?.Invoke();
    public event Action? DownloadsRequested;
    internal void OpenDownloads(object sender, RoutedEventArgs args) => DownloadsRequested?.Invoke();
    public event Action? ProviderRequested;
    public event Action? SyncRequested;
    internal event Action? RetryTitlesRequested;
    private void RetryTitles(object sender, RoutedEventArgs args) => RetryTitlesRequested?.Invoke();
    public event Action? SwitchRequested;
    public event Action? ExitRequested;
    public event Action? FullscreenRequested;

    internal HomeView(HomeViewModel model, WindowId owner, DetailService? details = null)
    {
        this.model = model;
        this.details = details;
        settingsPicker = new WindowsSettingsPicker(owner);
        InitializeComponent();
        AttachPosterSettings();
        InitializeNavigation();
        GuestGlow.UseDusk();
        Avatar = new ProfileButton(this, model);
        LibraryTools.Attach(this, model);
        LibraryTools.ViewChanged += ChangeLibraryLayout;
        AddHandler(PointerPressedEvent, new PointerEventHandler(DismissOutsideResume), true);
        HeroImage.PictureChanged += ShowHeroImage;
        TitleArtwork.PictureChanged += available =>
        {
            // Reserve no space until decoding succeeds. Keep this size when contrast mode hides the logo.
            TitleArtwork.Height = available ? 120 : 0;
            UpdateTitleArtwork();
            if (available && ShowingHome && TitleArtwork.Visibility == Visibility.Visible) DesktopMotion.Reveal(TitleArtwork);
        };
        ShadeText(Heading, HeadingShadow, 6);
        ShadeText(Synopsis, SynopsisShadow, 3);
        ConfigurePosterPresenter(Shelves, true);
        GettingFocus += FitPosterFocus;
        ConfigureContinuationRow(RecentShelf, RecentRow, RecentPrevious, RecentNext);
        ConfigureContinuationRow(UpcomingShelf, UpcomingRow, UpcomingPrevious, UpcomingNext);
        resultPaging = new ScrollPaging(ResultGrid, horizontal: false, () =>
        {
            if (active == SearchTab && !covered && !settingsOpen) model.PageResults();
        });
        model.PagingChanged += UpdatePaging;
        model.CatalogPageAdded += UpdateGenres;
        model.CatalogPageAdded += RefreshHomeRows;
        DataContext = model;
        model.CatalogFiltersChanged += UpdateCatalogFilters;
        UpdateCatalogFilters();
        SizeChanged += (_, _) => LayoutNavigation();
        Loaded += (_, _) =>
        {
            DesktopMotion.SystemSettings.AnimationsEnabledChanged += MotionChanged;
            DesktopMotion.ReducedChanged += UpdateHero;
            ApplyPreferences();
        };
        Unloaded += (_, _) =>
        {
            PreviewLibrary(null);
            DesktopMotion.SystemSettings.AnimationsEnabledChanged -= MotionChanged;
            DesktopMotion.ReducedChanged -= UpdateHero;
            SetVisibleFeature(null);
            StopRotation();
            DismissResume();
        };
        Feed.ViewChanged += (_, _) =>
        {
            TrackFeedOffset();
            UpdatePagerVisibility();
            UpdateNavigationSurface();
            UpdateHero();
        };
        HeroInfo.PointerEntered += (_, _) => { reading = true; UpdateRotation(); };
        HeroInfo.PointerExited += (_, _) => { reading = false; UpdateHero(); };
        Hero.GotFocus += (_, _) => UpdateHero();
        Hero.LostFocus += (_, _) => UpdateHero();
        model.PropertyChanged += (_, change) =>
        {
            if (string.IsNullOrEmpty(change.PropertyName) || change.PropertyName is nameof(model.Folders)
                or nameof(model.PinnedViews) or nameof(model.Catalogs) or nameof(model.Tracked) or nameof(model.DownloadShelf))
                RefreshHomeRows();
            if (change.PropertyName is nameof(model.HasSaved) or nameof(model.HasUpcoming))
                UpdateEmptyHome();
            if (string.IsNullOrEmpty(change.PropertyName) || change.PropertyName == nameof(model.HasRecent))
                ApplyPreferences();
            if (string.IsNullOrEmpty(change.PropertyName) || change.PropertyName == nameof(model.Featured))
                RefreshDots();
            if (change.PropertyName is nameof(model.Results) or nameof(model.Populated)) RefreshLibrary();
            if (change.PropertyName == nameof(model.Empty)) UpdateGlowActivity();
            if (change.PropertyName == nameof(model.NoResults)) RevealSearchResults();
            Alert.IsOpen = model.Error.Length > 0;
        };
        ShowPage(HomeTab);
        SetFullscreen(false);
    }

    private void ApplyPreferences()
    {
        ApplyProfileAppearance();
        RefreshLibrary();
        LayoutNavigation();
        var current = model.Settings.Current;
        ApplyCardStyle();
        RecentSection.Visibility = current.ShowContinueWatching ? model.HasRecent : Visibility.Collapsed;
        ApplyBanner();
        UpdateHero();
    }

    private void ApplyCardStyle()
    {
        var shelves = (HomeShelfLayout)Resources["ShelfLayout"];
        shelves.Apply(model.Settings.Current.HomeLayout, model.Settings.Current.Library);
        var (key, height) = model.Settings.Current.WatchStyle switch
        {
            ContinueWatchingStyle.Wide => ("ContinueWide", model.Layout.Size.Height + 27),
            ContinueWatchingStyle.Poster => ("ContinuePoster", shelves.PosterHeight + 74),
            _ => ("ContinueCard", shelves.CardHeight + 27)
        };
        var template = (DataTemplate)Resources[key];
        RecentRow.Height = UpcomingRow.Height = height;
        if (RecentRow.ItemTemplate != template) RecentRow.ItemTemplate = UpcomingRow.ItemTemplate = template;
    }

    internal void SetCovered(bool value)
    {
        if (!covered && value) ProfileAppearance.SetArtworkAccent(null);
        covered = value;
        if (covered) { PreviewLibrary(null); StopPreview(); DismissResume(); }
        else
        {
            UpdateArtworkMotion();
            model.RefreshDownloads();
            resultPaging.Check();
        }
        UpdateHero();
    }

    private void PagerEntered(object sender, PointerRoutedEventArgs args)
    {
        readingPager = true;
        UpdateRotation();
    }

    private void PagerExited(object sender, PointerRoutedEventArgs args)
    {
        readingPager = false;
        UpdateHero();
    }

    private void UpdateGlowActivity()
    {
        HeroGlow.Active = ShowingHome && BannerVisible &&
            Feed.VerticalOffset < Hero.ActualHeight && HeroGlow.Opacity > 0;
        GuestGlow.Active = ShowingHome && model.Empty == Visibility.Visible;
        UpdateControlAccent();
        if (HeroGlow.Active && palettePending) SampleHeroPalette();
    }

    private void UpdateControlAccent()
    {
        // A covered feed can still receive a decode while another page owns the caption.
        if (covered || !IsLoaded) return;
        ProfileAppearance.SetArtworkAccent(GuestGlow.Active ? 0x8D50E9 : HeroGlow.Active ? HeroGlow.Palette?.Primary : null,
            transition: HeroGlow.Active);
    }

    private void UpdateHero()
    {
        SearchShortcut.IsEnabled = ShowingHome && LaunchSearch.Visibility == Visibility.Visible;
        UpdateGlowActivity();
        SetVisibleFeature(ShowingHome && BannerVisible && (Feed.VerticalOffset == 0 || Feed.VerticalOffset < Hero.ActualHeight)
            ? model.Featured : null);
        UpdatePreview();
        UpdateRotation();
    }

    public void SetFullscreen(bool enabled)
    {
        EnterFull.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        ExitFull.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        var label = UiStrings.Current[enabled ? LabelKey.ActionExitFullscreen : LabelKey.TrailerEnterFullscreen];
        AutomationProperties.SetName(Full, label);
        ToolTipService.SetToolTip(Full, label);
    }

    // Follow the live glyph mask as the banner rotates. Keep the artwork outside the text unchanged.
    private static void ShadeText(TextBlock text, Border host, float blur)
    {
        text.Loaded += (_, _) =>
        {
            var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
            var shadow = compositor.CreateDropShadow();
            shadow.Mask = text.GetAlphaMask();
            shadow.Color = Colors.Black;
            shadow.Offset = new(0, 1, 0);
            shadow.BlurRadius = blur;
            shadow.Opacity = .88f;
            var layer = compositor.CreateSpriteVisual();
            layer.RelativeSizeAdjustment = System.Numerics.Vector2.One;
            layer.Shadow = shadow;
            ElementCompositionPreview.SetElementChildVisual(host, layer);
        };
        text.Unloaded += (_, _) => ElementCompositionPreview.SetElementChildVisual(host, null);
    }

    private void AttachArtworkScroll(object sender, RoutedEventArgs args)
    {
        // Only the backdrop extends outside the feed's viewport. Keep its motion in sync
        // on the compositor so scrolled buttons never enter the native drag region.
        feedMotion = ElementCompositionPreview.GetScrollViewerManipulationPropertySet(Feed);
        ElementCompositionPreview.SetIsTranslationEnabled(Artwork, true);
        var visual = ElementCompositionPreview.GetElementVisual(Artwork);
        var scroll = visual.Compositor.CreateExpressionAnimation("feed.Translation.Y");
        scroll.SetReferenceParameter("feed", feedMotion);
        visual.StartAnimation("Translation.Y", scroll);
        UpdateArtworkMotion();
    }

    private bool UsesSidebar => ActualWidth >= 768 && ActualHeight >= SidebarHeight + 16 &&
        model.Settings.Current.DesktopNavigation == DesktopNavigationLayout.Sidebar;

    private void Resize(object sender, SizeChangedEventArgs args) => ResizeHome(args.NewSize.Width, args.NewSize.Height);

    private void ResizeHome(double width, double height)
    {
        if (width <= 0 || height <= 0) return;
        var rail = UsesSidebar ? railInset : 0;
        var content = width - rail;
        if (model.Layout.Resize(content)) ApplyCardStyle();
        var gutter = DesignMetrics.PageGutter(width);
        var local = model.Featured?.Entry.File != null;
        // A cached video thumbnail can arrive or be released after the feed is visible.
        var singleLocal = local && model.FeaturedItems.Count == 1;
        var layout = model.Settings.Current.HomeLayout;
        var dense = layout == HomeLayout.Compact;
        var cinematic = layout == HomeLayout.Cinematic;
        var shortWindow = height < 460;
        var desktop = !singleLocal && !shortWindow && content >= 960;
        var cinemaDesktop = cinematic && desktop;
        // Reserve the compact controls and their bottom margin in the minimum hero
        // height. Ease the action inset back to normal as the full pager gains room.
        var pagerRow = pagerHeight + 16;
        var pagerSpace = singleLocal ? 0 : Math.Clamp(pagerRow - (content - FullPagerWidth) / 2, 0, pagerRow);
        // Interpolate the original desktop insets from 16:9 to 32:9 in logical pixels.
        var wide = singleLocal || shortWindow ? 0 : Math.Clamp(width / height * 9 / 16 - 1, 0, 1);
        var inset = gutter + (120 - gutter) * wide;
        // Let long titles, scaled text and stacked actions expand the banner before the first shelf.
        // A lone local video has no catalog summary, so keep its resume action near the top.
        var ideal = layout switch
        {
            // Leave space for the first row of artwork below the feature.
            HomeLayout.Cinematic when cinemaDesktop => Math.Max(400, height * .68),
            HomeLayout.Cinematic => Math.Max(418 + pagerSpace, height * .80),
            HomeLayout.Compact => Math.Max(220 + pagerSpace, height * .30),
            _ => Math.Max(322 + pagerSpace, height * .52)
        };
        if (singleLocal) ideal = Math.Min(ideal, width < 650 ? 366 : 310);
        var options = model.Settings.Current.Home;
        Hero.MinHeight = options.BannerHeight >= 0 ? height * options.BannerHeight / 100 :
            shortWindow ? Math.Min(ideal, Math.Max(278, height - 4)) : ideal;
        var bottom = shortWindow || dense ? 16 : cinematic ? 40 + 152 * wide : 24;
        if (cinemaDesktop) bottom = 24 + 20 * wide;
        HeroInfo.Margin = new Thickness(rail + inset, UsesSidebar ? 16 : HeaderHeight + 12, 32, bottom + pagerSpace);
        var copyWidth = Math.Max(0, content - inset - 32) * (singleLocal || content < 650 ? 1 : .58);
        if (desktop) copyWidth = content * .45;
        HeroInfo.MaxWidth = Math.Min(copyWidth, 760);
        FeaturedActions.Margin = new Thickness(0, shortWindow || dense ? 12 : cinematic && !cinemaDesktop ? 24 : 16, 0, 0);
        var tools = ViewDetails.Width + (local ? 0 : SaveFeature.Width) + 8;
        var actionWidth = HeroInfo.MaxWidth - tools - FeaturedActions.Spacing;
        PlayFeature.MaxWidth = Math.Max(0, actionWidth);
        PlayFeature.Padding = new Thickness(actionWidth < 160 ? 12 : 23, 0, actionWidth < 160 ? 12 : 23, 0);
        FeatureExtras.Visibility = shortWindow ? Visibility.Collapsed : Visibility.Visible;
        FeatureMetadata.Margin = new Thickness(0, dense ? 6 : cinematic ? 12 : 8, 0, 0);
        FeatureSummary.Margin = new Thickness(0, dense ? 6 : cinematic && !cinemaDesktop ? 16 : 8, 0, 0);
        // Short previews grow with their content. Reserve space for late metadata on longer ones.
        Synopsis.MaxLines = dense ? 1 : desktop ? 2 : cinematic ? 4 : 3;
        FeatureExtras.Height = local || dense || cinemaDesktop || !options.ShowSynopsis || options.BannerHeight >= 0
            ? double.NaN : Synopsis.LineHeight * Math.Max(3, Synopsis.MaxLines);
        TitleArtwork.Width = HeroInfo.MaxWidth * .74;
        TitleArtwork.MaxHeight = dense ? 44 : shortWindow ? 56 : cinematic ? 120 : 84;
        Heading.FontSize = shortWindow ? 26 : Math.Clamp(content * .055, 30,
            singleLocal || dense ? DesignMetrics.Size("CatalogHeadingSize") : cinematic ? DesignMetrics.MediaHeadingSize : 40);
        Heading.MaxLines = shortWindow || dense ? 1 : cinematic && !singleLocal ? 3 : 2;
        Shelves.Margin = new Thickness(rail + gutter, BannerVisible || UsesSidebar ? 14 : HeaderHeight + 16, 0, 24);
        ResizeWelcome(width, height, rail, shortWindow);
        var compactPager = content < FullPagerWidth;
        PagerSurface.HorizontalAlignment = compactPager ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        PagerSurface.Margin = compactPager ? new Thickness(rail, 0, 0, 8) : new Thickness(0, 0, inset, bottom);
        Alert.Margin = new Thickness(rail + gutter, UsesSidebar ? 16 : 72, gutter, 16);
        ArtworkTopShade.Height = desktop ? 100 : 160;
        ArtworkFade.Height = dense ? 160 : desktop ? 260 : cinematic ? 300 : 230;
        artworkOverlap = ArtworkFade.Height * .6;
        FitArtwork();
    }

    private void HeroResized(object sender, SizeChangedEventArgs args)
    {
        FitArtwork();
        UpdateHero();
    }

    private void FitArtwork()
    {
        // Fade into the first shelf, keeping later shelves clear of the artwork.
        Artwork.Height = Hero.ActualHeight + artworkOverlap - Artwork.Margin.Top;
        UpdateArtworkMotion();
        UpdatePagerVisibility();
    }

    private void ResizeWelcome(double width, double height, double rail, bool shortWindow)
    {
        var content = width - rail;
        var stackGuestActions = content < 820;
        GuestScene.Background = Brush(stackGuestActions ? "WelcomeCompactShade" : "WelcomeShade");
        // Keep the sun above the stacked actions even on a tall, narrow window.
        GuestScene.Padding = new Thickness(0, 0, 0, stackGuestActions ? Math.Max(height * .27, height - width) : 0);
        var welcomeInset = Math.Max(24, content * .07);
        EmptyState.Margin = new Thickness(rail + welcomeInset, shortWindow ? 68 : 84, welcomeInset, shortWindow ? 8 : 48);
        EmptyState.VerticalAlignment = stackGuestActions ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        GuestHeading.FontSize = DesignMetrics.Size(content < 650 ? "CatalogHeadingSize" : "WelcomeHeadingSize");
        GuestHint.MaxWidth = stackGuestActions ? 320 : double.PositiveInfinity;
        GuestCopy.Width = stackGuestActions ? Math.Clamp(content - 2 * welcomeInset, 1, 420) : Math.Min(590, content * .5);
        GuestVideo.MaxWidth = stackGuestActions ? GuestCopy.Width : GuestCopy.Width * .5;
        Grid.SetColumnSpan(GuestVideo, stackGuestActions ? 2 : 1);
        Grid.SetColumnSpan(GuestProvider, stackGuestActions ? 2 : 1);
        Grid.SetColumn(GuestProvider, stackGuestActions ? 0 : 1);
        Grid.SetRow(GuestProvider, stackGuestActions ? 1 : 0);
        GuestVideo.HorizontalAlignment = GuestProvider.HorizontalAlignment =
            stackGuestActions ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
    }

    // Size for the full pager before the remaining providers finish populating it.
    private const int MaxFeatured = 8;
    private double FullPagerWidth => (MaxFeatured + 2) * pagerHeight + 464;

    private void UpdatePagerVisibility()
    {
        // Let the pager scroll up to the top bar. The side rail stays outside the feed.
        var top = Hero.ActualHeight - Feed.VerticalOffset - PagerSurface.Margin.Bottom - pagerHeight - 8;
        var compact = ActualWidth - (UsesSidebar ? railInset : 0) < FullPagerWidth;
        var visible = Dots.Children.Count > 1 && top >= (UsesSidebar ? 0 : HeaderHeight);
        PagerSurface.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Dots.Visibility = visible && !compact ? Visibility.Visible : Visibility.Collapsed;
        CompactPager.Visibility = visible && compact ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StepFeatured(object sender, RoutedEventArgs args)
    {
        var count = Dots.Children.Count;
        if (count > 1) SelectFeatured((model.SelectedIndex + (ReferenceEquals(sender, FeaturedNext) ? 1 : -1) + count) % count);
    }

    private void Navigate(object sender, RoutedEventArgs args) => ShowPage((Button)sender);
    private void OpenSearch(object sender, RoutedEventArgs args) => ShowPage(SearchTab);

    internal event Action? BackChanged;
    public bool CanGoBack => active != HomeTab;

    public void GoBack() => ReturnHome(FocusState.Keyboard);

    private void ReturnHome(FocusState focus)
    {
        ShowPage(HomeTab);
        HomeTab.Focus(focus);
    }

    private void ShowPage(Button page, string? query = null)
    {
        var changed = active != null && active != page;
        if (!ReferenceEquals(page, HomeTab)) { StopPreview(); DismissResume(); }
        if (ReferenceEquals(active, HomeTab) && ReferenceEquals(page, HomeTab))
            Feed.ChangeView(null, 0, null, !DesktopMotion.Enabled);
        active = page;
        if (changed) RememberTab();
        LayoutNavigation();
        var home = ReferenceEquals(HomeTab, page);
        var search = ReferenceEquals(SearchTab, page);
        if (home && IsLoaded) model.RefreshDownloads();
        Front.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        Library.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        model.Search(query ?? (changed || search ? "" : SearchText), search);
        RefreshSearches();
        if (changed && !home) ChangeLibraryLayout();
        RefreshLibrary();
        UpdateCatalogFilters();
        if (changed) DesktopMotion.Reveal(home ? Front : Library, offsetY: 5);
        if (changed) BackChanged?.Invoke();
        if (search && query == null) SearchFocusRequested?.Invoke();
        UpdateHero();
    }

    private static Brush Brush(string key) => (Brush)Microsoft.UI.Xaml.Application.Current.Resources[key];

    private void RefreshDots()
    {
        ApplyBanner();
        var count = model.FeaturedItems.Count > 1 ? Math.Min(model.FeaturedItems.Count, MaxFeatured) : 0;
        if (Dots.Children.Count != count)
        {
            StopRotation();
            Dots.Children.Clear();
            for (var index = 0; index < count; index++)
            {
                var dot = new ChoiceButton
                {
                    Style = DesignMetrics.Style("SplitIconButton"), Tag = index,
                    Content = new Border
                    {
                        Height = 8, CornerRadius = new(4),
                        Child = new Border { CornerRadius = new(4), RenderTransform = new TranslateTransform(), IsHitTestVisible = false }
                    }
                };
                dot.Click += (_, _) => SelectFeatured((int)dot.Tag);
                Dots.Children.Add(dot);
            }
        }
        FeaturedIndex.Text = $"{model.SelectedIndex + 1} / {count}";
        var entry = model.Featured?.Entry;
        PlayFeature.Visibility = model.Featured?.CanPlay == true ? Visibility.Visible : Visibility.Collapsed;
        SaveFeature.Visibility = entry is { File: null } ? Visibility.Visible : Visibility.Collapsed;
        SaveFeature.IsEnabled = entry != null && model.CanEdit(entry);
        var saved = entry?.InLibrary == true;
        FeaturedLibraryIcon.Glyph = (string)App.Current.Resources[saved ? "LibrarySavedGlyph" : "LibraryAddGlyph"];
        SaveFeature.Foreground = Brush(saved ? "CinematicInk" : "PrimaryText");
        if (saved) SaveFeature.Background = Brush("CinematicAccent");
        else SaveFeature.ClearValue(BackgroundProperty);
        AutomationProperties.SetItemStatus(SaveFeature, saved ? UiStrings.Current[LabelKey.ActionSaved] : "");
        ResizeHome(Front.ActualWidth, Front.ActualHeight);
        UpdatePager();
        UpdateHero();
    }

    private void HandleKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Escape && resumeTarget != null)
        {
            DismissResume(animate: true);
            args.Handled = true;
            return;
        }
        if (args.Key == VirtualKey.Escape && CanGoBack)
        {
            args.Handled = true;
            ReturnHome(FocusState.Keyboard);
        }
    }

    internal async void Settings(object sender, RoutedEventArgs args)
    {
        if (settingsOpen || model.Lifetime.IsCancellationRequested) return;
        // Escape changes WinUI's last input to keyboard even when Settings was clicked.
        // Remember the opening interaction before the menu and its focus disappear.
        var focus = sender is Control { FocusState: FocusState.Keyboard } ? FocusState.Keyboard : FocusState.Pointer;
        StopPreview();
        DismissResume();
        settingsOpen = true;
        UpdateHero();
        using var updates = CreateUpdates?.Invoke();
        var dialog = new SettingsDialog(model.Settings, settingsPicker, model.ProfileName, model.CanSync,
            DesktopMotion.Enabled, model.Lifetime, model.Tracking, model.ProviderLabel, model.SignOutLabel, DeviceSettings?.Invoke(), updates)
            { XamlRoot = XamlRoot };
        dialog.HomePanel.Configure(model, partyAvailable);
        try
        {
            var previous = model.Settings.Current;
            var result = await ShowProfileDialogAsync(dialog);
            if (model.Lifetime.IsCancellationRequested) return;
            model.UpdateTracking();
            if (previous != model.Settings.Current) model.ApplySettings();
            if (previous.Home.StartupPage != model.Settings.Current.Home.StartupPage) RememberTab();
            if (result == ContentDialogResult.Primary && dialog.Destination != SettingsDestination.Sync &&
                model.Settings.HasPendingChanges) model.RequestSync(ProfileResources.Preferences);
            switch (dialog.Destination)
            {
                case SettingsDestination.None:
                    // The sidebar may have been replaced by the top bar on Save.
                    var opener = ReferenceEquals(sender, SidebarSettings) && UsesSidebar ? SidebarSettings :
                        ReferenceEquals(sender, HeaderSettings) && HeaderCommands != null ? HeaderSettings : Avatar;
                    if (opener.IsLoaded && opener.IsEnabled) opener.Focus(focus);
                    break;
                case SettingsDestination.Install when InstallFromSettings != null &&
                    updates?.Release is { } release && updates.Package is { } package:
                    await InstallFromSettings(release, package);
                    break;
                case SettingsDestination.Addons: ProviderRequested?.Invoke(); break;
                case SettingsDestination.Plugins: PluginsRequested?.Invoke(); break;
                case SettingsDestination.Servers: ServersRequested?.Invoke(); break;
                case SettingsDestination.Account: ExitRequested?.Invoke(); break;
                case SettingsDestination.Sync when model.CanSync == Visibility.Visible: SyncRequested?.Invoke(); break;
            }
        }
        finally
        {
            settingsOpen = false;
            UpdateHero();
        }
    }

    internal async void ManageCollections(object sender, RoutedEventArgs args)
    {
        if (model.Lifetime.IsCancellationRequested || settingsOpen) return;
        settingsOpen = true;
        UpdateHero();
        try
        {
            var dialog = new CollectionDialog(model.Collections, model) { XamlRoot = XamlRoot };
            if (await ShowProfileDialogAsync(dialog) == ContentDialogResult.Primary && !model.Lifetime.IsCancellationRequested)
                model.ProjectCollections();
        }
        finally { settingsOpen = false; UpdateHero(); }
    }

    private void InspectFeatured(object sender, RoutedEventArgs args)
    {
        if (model.Featured is { } card) DetailsRequested?.Invoke(card.Entry);
    }

    private void PlayFeatured(object sender, RoutedEventArgs args)
    {
        if (model.Featured is { CanPlay: true } feature) ResumeRequested?.Invoke(feature.Entry);
    }

    private void SaveFeatured(object sender, RoutedEventArgs args)
    {
        if (model.Featured?.Entry is { File: null } entry && model.CanEdit(entry)) SaveRequested?.Invoke(entry);
    }

    private (ListViewBase List, TitleCard Card)? posterOrigin;

    // ItemClick can arrive before a pointer-activated container acquires focus. Keep
    // the item itself so virtualization can replace its container during navigation.
    internal bool RestorePoster()
    {
        if (posterOrigin is not { } origin) return false;
        posterOrigin = null;
        var (list, card) = origin;
        if (!list.IsLoaded) return false;
        var item = list.Items.Contains(card) ? card : list.Items.OfType<TitleCard>()
            .FirstOrDefault(c => card.Entry.File is { } file ? c.Entry.File?.Matches(file.Path) == true :
                c.Entry.File == null && c.Entry.Title.ContentId == card.Entry.Title.ContentId &&
                c.Entry.Title.CatalogType() == card.Entry.Title.CatalogType());
        if (item == null) return false;
        UpdateLayout();
        if (list.ContainerFromItem(item) is not Control)
        {
            list.ScrollIntoView(item);
            list.UpdateLayout();
        }
        // Let WinUI follow the last input device. Pointer navigation should not
        // leave a keyboard focus rectangle around the poster, caption and gutter.
        return list.ContainerFromItem(item) is Control container && container.Focus(FocusState.Programmatic);
    }

    private void Inspect(object sender, ItemClickEventArgs args)
    {
        posterOrigin = ((ListViewBase)sender, (TitleCard)args.ClickedItem);
        if (args.ClickedItem is DownloadCard download)
        {
            PlayDownloadRequested?.Invoke(download.DownloadId);
            return;
        }
        if (active == SearchTab) UpdateSearches(SearchText);
        DetailsRequested?.Invoke(((TitleCard)args.ClickedItem).Entry);
    }
    private void InspectContinuation(object sender, ItemClickEventArgs args)
    {
        posterOrigin = ((ListViewBase)sender, (TitleCard)args.ClickedItem);
        ContinueRequested?.Invoke(((TitleCard)args.ClickedItem).Entry);
    }
    public void Search(string text)
    {
        if (active == HomeTab)
        {
            ShowPage(SearchTab, text);
            return;
        }

        model.Search(text, active == SearchTab);
        RefreshSearches();
        UpdateCatalogFilters();
    }

    public void SubmitSearch()
    {
        if (active == SearchTab) UpdateSearches(SearchText);
        if (active != HomeTab && model.Results.Count > 0) ResultGrid.Focus(FocusState.Keyboard);
    }

    internal void ConfigureProvider(object sender, RoutedEventArgs args) => ProviderRequested?.Invoke();
    internal void SignOut(object sender, RoutedEventArgs args) => ExitRequested?.Invoke();
    internal void Switch(object sender, RoutedEventArgs args) => SwitchRequested?.Invoke();
    internal void Pick(object sender, RoutedEventArgs args) => OpenRequested?.Invoke();
    private void Expand(object sender, RoutedEventArgs args) => FullscreenRequested?.Invoke();
    private void DismissError(InfoBar sender, InfoBarClosedEventArgs args) => model.Error = "";
}
