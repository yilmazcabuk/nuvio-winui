using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Nuvio.Application.Details;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Accounts;
using Nuvio.Desktop.Artwork;
using Nuvio.Desktop.Home;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;
using Nuvio.Infrastructure.Metadata;
using Nuvio.Infrastructure.Streams;
using Nuvio.Windows.Integration;
using Windows.UI.ViewManagement;

namespace Nuvio.Desktop;

/// <summary>Production views without shell chrome, using only the repository's offline artwork and a fresh guest.</summary>
internal static class DesignScreens
{
    internal static async Task CaptureAsync(Window window, List<string> results, [CallerFilePath] string source = "")
    {
        var testId = Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable("NUVIO_TEST_PROFILE", testId);
        var sandbox = DesktopServices.ProfileRoot();
        if (Path.GetFileName(sandbox) != testId || Directory.Exists(sandbox))
            throw new InvalidOperationException("A new disposable guest directory is required.");
        var output = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "design-screens"));
        using var services = new DesktopServices();
        var profile = services.ForGuest(null);
        var root = new Grid { Background = (Brush)App.Current.Resources["Surface"], IsHitTestVisible = false };
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        root.Loaded += (_, _) => loaded.TrySetResult();
        window.Content = root;
        window.Activate();
        var reduced = DesktopMotion.Reduced;
        DesktopMotion.Reduced = true;
        try
        {
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var signIn = new SignInView(new SignInViewModel(services.Accounts, "", () => { }, (_, _) => { }));
            root.Children.Add(signIn);
            await Capture("sign-in", root, () => CheckGlow((ArtworkGlow)signIn.FindName("SignInGlow")));
            await Home("guest", "Library", []);
            var directory = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "../VisualFixtures"));
            var catalog = await DesktopServices.ReadCatalogAsync(directory, default);
            await Home("home", catalog.Name, catalog.Titles);
            // Populate Details from the same offline artwork, including the real episode layout.
            using var addons = new AddonStreamProvider();
            using var client = new HttpClient();
            var store = new ProtectedMetadataStore(sandbox, bytes => bytes.ToArray(), bytes => bytes.ToArray());
            var service = new DetailService(profile.Catalog, new MetadataProvider(addons, client, "", ""),
                store, TimeProvider.System, Random.Shared);
            foreach (var type in new[] { "series", "movie" })
            {
                var title = catalog.Titles[0] with { ContentType = type };
                EpisodeDetails[] episodes = type == "movie" ? [] : catalog.Titles.Skip(1).Take(8)
                    .Select((item, index) => new EpisodeDetails(new(item.ContentId, 1, index + 1, item.Name)
                        { Thumbnail = item.Background }, item.Description)).ToArray();
                var data = new TitleDetails(title, episodes) { Trailer = Trailer.YouTube("abcdefghijk") };
                await store.WriteAsync(new([], type, title.ContentId, ""), "title", new DetailResult(data, service.Now), default);
                var details = new Details.DetailsView(new(title, null, null), editable: true, service);
                details.EnableTrailers(profile.Trailers);
                // RenderTargetBitmap includes the offscreen episode gradient unless we clip to the window.
                details.SizeChanged += (_, args) => details.Clip = new RectangleGeometry
                    { Rect = new(0, 0, args.NewSize.Width, args.NewSize.Height) };
                root.Children.Clear();
                root.Children.Add(details);
                await Check(() => ((Button)details.FindName("TrailerToggle")).ActualWidth > 0, $"Offline {type} trailer is visible");
                await Capture("trailer-" + type, root);
                details.ApplyPreferences(new(DetailsLayout: DetailsLayout.Cinematic));
                await Capture("cinematic-" + type, root);
            }
        }
        finally
        {
            window.Content = null;
            DesktopMotion.Reduced = reduced;
            DesktopServices.ResetCatalog();
            await profile.Downloads.StopAsync();
            profile.Tracking?.Dispose();
            profile.Plugins.Dispose();
            profile.Cloud.Dispose();
            if (Directory.Exists(sandbox)) Directory.Delete(sandbox, recursive: true);
        }

        async Task Home(string name, string shelf, IReadOnlyList<LibraryTitle> titles)
        {
            var identity = titles.Count == 0 ? null : new AccountProfile("fixture", 1, "Alex", false);
            var model = new HomeViewModel(profile.Library, profile.Catalog, profile.Saved, profile.Settings, profile.Sync,
                profile.NextUp, titles, identity, shelf, profile.Tracking, profile.Collections);
            var page = new HomeView(model, window.AppWindow.Id);
            root.Children.Clear();
            root.Children.Add(page);
            // Include the profile in the command group even in captures without a window caption.
            page.Avatar.HorizontalAlignment = HorizontalAlignment.Right;
            page.Avatar.VerticalAlignment = VerticalAlignment.Top;
            root.Children.Add(page.Avatar);
            page.SearchContextChanged += PositionProfile;
            PositionProfile();
            void PositionProfile()
            {
                if (page.HeaderCommands is { } slot)
                {
                    page.Avatar.Margin = new Thickness(0, page.Margin.Top + slot.CenterY - page.Avatar.Height / 2, slot.ProfileInset, 0);
                    page.Avatar.Visibility = Visibility.Visible;
                }
                else page.Avatar.Visibility = page.Margin.Top > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            try
            {
                await model.RestoreAsync();
                await model.ReloadAsync();
                var hero = (CoverImage)page.FindName("HeroImage");
                var probe = new Image();
                if (titles.Count != 0)
                    await Check(() => hero.CopyPictureTo(probe), "Offline banner loads");
                var glow = (ArtworkGlow)page.FindName(titles.Count == 0 ? "GuestGlow" : "HeroGlow");
                await Capture(name, root, async () =>
                {
                    await CheckGlow(glow, page);
                    if (titles.Count == 0 || ProfileAppearance.Contrast.HighContrast) return;

                    // The initial decode may have happened in a compact window. Compare hues, not exact pixels.
                    var eclipse = glow.Palette ?? throw new InvalidOperationException("Eclipse artwork has no palette.");
                    var action = (Button)page.FindName("PlayFeature");
                    var accent = (SolidColorBrush)App.Current.Resources["CinematicAccent"];
                    var profileAccent = (SolidColorBrush)App.Current.Resources["Accent"];
                    var marker = (Border)page.FindName("SelectionMarker");
                    var ink = (SolidColorBrush)App.Current.Resources["CinematicInk"];
                    await Check(() => accent.Color.R > accent.Color.B && action.Background == accent &&
                        action.Foreground == ink && marker.Background == accent,
                        "Warm artwork colors the selected tab and Play with contrasting ink");
                    model.Select(1);
                    model.Select(2);
                    model.Select(3);
                    await Check(() => glow.Palette is { } sea && sea != eclipse &&
                        (sea.Primary >> 8 & 255) > (sea.Primary >> 16), "Rapid selection settles on the cool lagoon palette");
                    await Check(() => accent.Color.G > accent.Color.R && action.Background == accent &&
                        marker.Background == accent && !accent.Color.Equals(profileAccent.Color),
                        "Play and the selected tab follow the final title after rapid changes");
                    await Save("home-lagoon", 1200, root);
                    await CaptureNavigation();
                    try
                    {
                        DesktopMotion.Reduced = false;
                        model.Select(0);
                        await Check(() => glow.Palette is { } sun && (sun.Primary >> 16) > (sun.Primary & 255),
                            "Returning to the eclipse restores its warm palette");
                        await Check(() => glow.Children.Count == 1 &&
                            glow.IsDrifting == (DesktopMotion.Enabled && root.XamlRoot.IsHostVisible),
                            "The title transition releases the previous gradient");
                    }
                    finally { DesktopMotion.Reduced = true; }

                    page.SetCovered(true);
                    await Check(() => accent.Color.Equals(profileAccent.Color), "Covered Home releases the artwork accent");
                    model.Select(3);
                    await Check(() => hero.CopyPictureTo(probe) && glow.Palette == null && !glow.IsDrifting,
                        "Covered Home defers sampling a new picture");
                    page.SetCovered(false);
                    await Check(() => glow.Palette is { } sea && (sea.Primary >> 8 & 255) > (sea.Primary >> 16),
                        "Revealing Home samples the new picture");
                    model.Select(0);
                    await Check(() => glow.Children.Count == 1 && !glow.IsDrifting &&
                        glow.Palette is { } sun && (sun.Primary >> 16) > (sun.Primary & 255),
                        "Reduced motion switches palettes without a fade");
                });
                async Task CaptureNavigation()
                {
                    // Use the production search and profile controls, reserving the shell's caption inset.
                    var caption = (TitleBarLayout)App.Current.Resources["TitleBarLayout"];
                    var settings = profile.Settings.Current;
                    var search = new TitleBarSearchBox
                    {
                        Height = TitleBarLayout.SearchHeight(DesktopMotion.SystemSettings.TextScaleFactor),
                        Width = 480, HorizontalAlignment = HorizontalAlignment.Center
                    };
                    search.SetTarget(page);
                    search.Margin = new Thickness(0, (48 - search.Height) / 2, 0, 0);
                    root.Children.Add(search);
                    caption.SetHeight(48);
                    page.Margin = caption.Inset;
                    page.EnableParty();
                    try
                    {
                        await Task.Delay(250);
                        var slot = page.HeaderCommands ?? throw new InvalidOperationException("No desktop command slot.");
                        search.Visibility = slot.ShowSearchButton ? Visibility.Collapsed : Visibility.Visible;
                        PositionProfile();
                        page.UpdateLayout();
                        await Save("navigation-top", 1200, root);
                        await CaptureContinueWatching();
                        var menu = (MenuFlyout)page.Avatar.Flyout;
                        menu.ShowAt(page.Avatar);
                        try
                        {
                            await Check(() => menu.IsOpen && menu.Items.Where(item => item.Visibility == Visibility.Visible)
                                .OfType<MenuFlyoutItem>().Select(item => item.Name).SequenceEqual(new[] { "ProfileHeader", "SwitchProfile",
                                    "CalendarLink", "DownloadsLink", "CloudLink", "PartyLink", "SignOut" }) &&
                                menu.Items[0] is MenuFlyoutItem { Text: "Alex", ActualHeight: > 0 },
                                "The signed-in menu shows the active profile, switch action and available media commands");
                            DependencyObject presenter = menu.Items[0];
                            while (presenter is not MenuFlyoutPresenter) presenter = VisualTreeHelper.GetParent(presenter);
                            await Save("profile-menu", 1200, (FrameworkElement)presenter);
                        }
                        finally { menu.Hide(); }
                        await Check(() => !menu.IsOpen, "Profile menu closes");
                        await profile.Settings.SaveAsync(settings with { DesktopNavigation = DesktopNavigationLayout.Sidebar });
                        model.ApplySettings();
                        await Check(() => ((StackPanel)page.FindName("Tabs")).Orientation == Orientation.Vertical,
                            "The same populated feed can move its controls into the side rail");
                        search.HorizontalAlignment = HorizontalAlignment.Center;
                        search.Visibility = Visibility.Visible;
                        search.Width = 480;
                        search.Margin = new Thickness(0, (48 - search.Height) / 2, 0, 0);
                        page.Avatar.Margin = new Thickness(0, 0, 24, 0);
                        await Task.Delay(250);
                        await Save("navigation-side", 1200, root);
                        foreach (var layout in Enum.GetValues<HomeLayout>())
                        {
                            await profile.Settings.SaveAsync(profile.Settings.Current with { HomeLayout = layout });
                            model.ApplySettings();
                            await Task.Delay(250);
                            await Save("home-" + layout.ToString().ToLowerInvariant(), 1200, root);
                        }
                    }
                    finally
                    {
                        search.SetTarget(null);
                        root.Children.Remove(search);
                        caption.SetHeight(0);
                        page.Margin = caption.Inset;
                        await profile.Settings.SaveAsync(settings);
                        model.ApplySettings();
                    }
                }
                async Task CaptureContinueWatching()
                {
                    var row = (GridView)page.FindName("RecentRow");
                    var section = (StackPanel)page.FindName("RecentSection");
                    var previous = section.Visibility;
                    try
                    {
                        // Add checkpoints to the in-memory gallery only. Exercise the real card template and progress bar.
                        foreach (var (title, minutes) in titles.Take(4).Zip(new[] { 23, 52, 7, 45 }))
                        {
                            var progress = PlaybackProgress.Capture(new(1, title.ContentId, title.ContentId, title.Name),
                                minutes * 60_000, 93 * 60_000, false, 1);
                            model.Recent.Add(new(new(title, null, progress), model.Layout, profile.Settings.Current));
                        }
                        section.Visibility = Visibility.Visible;
                        await Check(() => row.ContainerFromIndex(0) is GridViewItem { ContentTemplateRoot: Grid tile } &&
                            tile.Children.OfType<CoverImage>().Single().Picture != null &&
                            tile.Children.OfType<ProgressBar>().Single() is { Value: > 0, Visibility: Visibility.Visible },
                            "Continue Watching renders landscape artwork with playback progress");
                        await Task.Delay(450);
                        await Save("home-continue", 1200, root);
                        if (!ProfileAppearance.Contrast.HighContrast)
                        {
                            var shelf = (ArtworkGlow)page.FindName("ShelfGlow");
                            ((GridViewItem)row.ContainerFromIndex(0)).Focus(FocusState.Keyboard);
                            await Check(() => shelf.Palette.HasValue, "Continue Watching lights the lower Home feed");
                            ((Button)page.FindName("HomeTab")).Focus(FocusState.Keyboard);
                            await Check(() => !shelf.Palette.HasValue, "Leaving the shelf clears its lighting");
                        }
                    }
                    finally
                    {
                        section.Visibility = previous;
                        model.Recent.Clear();
                    }
                }
                if (titles.Count != 0)
                {
                    hero.Landscape = null;
                    await Check(() => glow.Palette == null && glow.Children.Count == 0 && !glow.IsDrifting &&
                        ((SolidColorBrush)App.Current.Resources["CinematicAccent"]).Color.Equals(((SolidColorBrush)App.Current.Resources["Accent"]).Color),
                        "Missing artwork clears the featured tint");
                    var tab = new ButtonAutomationPeer((Button)page.FindName("LibraryTab"));
                    ((IInvokeProvider)tab.GetPattern(PatternInterface.Invoke)).Invoke();
                    await Task.Delay(100);
                    var tools = (LibraryToolbar)page.FindName("LibraryTools");
                    if (tools.Visibility != Visibility.Visible || model.Results.Count != titles.Count ||
                        !await tools.SaveAsync(LibrarySort.TitleDescending, LibraryFilter.Unwatched))
                        throw new InvalidOperationException("Could not display the offline library with active filters.");
                    await Capture("library", root, async () =>
                    {
                        var ambient = (ArtworkGlow)page.FindName("BrowseGlow");
                        var grid = (GridView)page.FindName("ResultGrid");
                        await Check(() => grid.ContainerFromIndex(1) is GridViewItem { ContentTemplateRoot: not null },
                            "Library realizes a second poster");
                        if (!ProfileAppearance.Contrast.HighContrast)
                        {
                            await Check(() => ambient.Palette.HasValue && ambient.Palette != ProfileAppearance.AmbientPalette,
                                "The first poster lights the Library on entry");
                            var first = ambient.Palette;
                            ((GridViewItem)grid.ContainerFromIndex(1)).Focus(FocusState.Keyboard);
                            await Check(() => ambient.Palette.HasValue && ambient.Palette != first &&
                                ambient.Palette != ProfileAppearance.AmbientPalette,
                                "Keyboard focus lights the Library with the displayed poster");
                            ProfileAppearance.Apply(profile.Settings.Current with { Ambient = new(Browse: false) });
                            await Check(() => ambient.Visibility == Visibility.Collapsed, "Browse lights can be disabled separately");
                            ProfileAppearance.Apply(profile.Settings.Current);
                            await Save("library-ambient", 1200, root);
                        }
                        foreach (var name in new[] { "Sort", "Filter" })
                        {
                            var trigger = (Button)tools.FindName(name);
                            var menu = (MenuFlyout)trigger.Flyout;
                            menu.ShowAt(trigger);
                            try
                            {
                                await Check(() => menu.IsOpen && menu.Items.Count > 0 && menu.Items[0].ActualHeight >= 56,
                                    $"Library {name} realizes the poster menu");
                                var rows = menu.Items.OfType<ToggleMenuFlyoutItem>().ToArray();
                                var current = rows.Single(row => row.IsChecked);
                                await Check(() => DialogPresentation.Part(current, "CheckGlyph")?.Opacity == 1,
                                    $"Library {name} shows a checked choice");
                                var stack = (Grid)current.Tag;
                                await Check(() => stack.Children.Count == 3 && stack.Children.Cast<Grid>()
                                    .All(tile => tile.Children.OfType<CoverImage>().Single().Picture != null),
                                    $"Library {name} loads the first three posters");
                                DependencyObject element = current;
                                while (element is not MenuFlyoutPresenter) element = VisualTreeHelper.GetParent(element);
                                await Save($"library-{name.ToLowerInvariant()}-menu", 1200, (FrameworkElement)element);
                            }
                            finally { menu.Hide(); }
                            await Check(() => !menu.IsOpen, $"Library {name} closes");
                        }
                    });
                    return;
                }

                var original = model.Settings.Current;
                await model.Settings.SaveAsync(original with
                {
                    ColorTheme = ProfileTheme.Violet, DesktopNavigation = DesktopNavigationLayout.Sidebar, RotationSeconds = 5
                });
                ProfileAppearance.Apply(model.Settings.Current);
                using var updates = new Integration.UpdatesPanel(services.Updates, false, inline: true);
                var dialog = new SettingsDialog(model.Settings, new WindowsSettingsPicker(window.AppWindow.Id),
                    model.ProfileName, model.CanSync, true, model.Lifetime, model.Tracking, model.ProviderLabel, model.SignOutLabel,
                    new(new(Icon: WindowIcon.RoseGold), _ => null, _ => new[] { ShortcutResult.Updated }), updates)
                    { XamlRoot = root.XamlRoot };
                var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                dialog.Opened += (_, _) => opened.TrySetResult();
                var showing = dialog.ShowDismissibleAsync();
                try
                {
                    await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    // Capture only the opaque settings surface. The native popup's dimmer is a separate visual.
                    var surface = DialogPresentation.Part(dialog, "BackgroundElement")!;
                    if (!ProfileAppearance.Contrast.HighContrast)
                        await Check(() => DialogPresentation.Part(surface, "DialogGlow") is ArtworkGlow
                            { ActualWidth: > 0, ActualHeight: > 0, IsHitTestVisible: false },
                            "Settings has a decorative light below its content");
                    async Task CaptureSection(string name, int width)
                    {
                        var link = ((StackPanel)dialog.FindName("Links")).Children.OfType<ChoiceButton>()
                            .Single(link => Equals(link.Tag, name + "Section"));
                        var picker = (ComboBox)dialog.FindName("SectionPicker");
                        if (picker.Visibility == Visibility.Visible) picker.SelectedItem = link.Content;
                        else ((IInvokeProvider)new ButtonAutomationPeer(link).GetPattern(PatternInterface.Invoke)).Invoke();
                        var pageBody = (FrameworkElement)dialog.FindName(name + "Page");
                        await Check(() => link.Selected && pageBody.Visibility == Visibility.Visible && pageBody.ActualHeight > 0,
                            $"Settings opens {name} at {width}");
                        if (name == "Device")
                        {
                            var icon = (Image)dialog.FindName("DeviceIcon");
                            var taskbar = (Image)dialog.FindName("TaskbarIcon");
                            await Check(() => icon.Source != null && taskbar.Source == icon.Source,
                                $"Window and taskbar preview the same icon at {width}");
                        }
                        await Task.Delay(120);
                        if (name != "Device" || width == 1200)
                            await Save($"settings-{name.ToLowerInvariant()}", width, surface);
                        if (name != "Device") return;

                        await Save("settings-pc", width, surface);
                        var shortcuts = (Button)dialog.FindName("Shortcuts");
                        ((IInvokeProvider)new ButtonAutomationPeer(shortcuts).GetPattern(PatternInterface.Invoke)).Invoke();
                        var prompt = (FrameworkElement)dialog.FindName("ShortcutPrompt");
                        await Check(() => prompt.Visibility == Visibility.Visible && prompt.ActualHeight > 0 && surface.ActualWidth <= 400,
                            $"Shortcut confirmation opens at {width}");
                        await Task.Delay(120);
                        await Save("settings-shortcuts", width, surface);
                        var close = (Button)dialog.FindName("CloseShortcutPrompt");
                        ((IInvokeProvider)new ButtonAutomationPeer(close).GetPattern(PatternInterface.Invoke)).Invoke();
                        await Check(() => shortcuts.FocusState != FocusState.Unfocused,
                            $"Closing the confirmation returns to Update shortcuts at {width}");
                        foreach (var (button, label) in new[] { ("WindowsOptions", "windows"), ("UpdateOptions", "updates") })
                        {
                            var header = (DisclosureButton)dialog.FindName(button);
                            header.Focus(FocusState.Pointer);
                            var invoke = (IInvokeProvider)new ButtonAutomationPeer(header).GetPattern(PatternInterface.Invoke);
                            invoke.Invoke();
                            await Check(() => header.Expanded, $"Inline {label} opens at {width}");
                            await Task.Delay(200);
                            await Save("settings-" + label, width, surface);
                            invoke.Invoke();
                            await Check(() => !header.Expanded, $"Inline {label} closes at {width}");
                        }
                    }

                    async Task CaptureAmbient(int width)
                    {
                        dialog.Search(UiStrings.Current[LabelKey.AmbientMode]);
                        var block = (FrameworkElement)dialog.FindName("AmbientBlock");
                        var viewport = (ScrollViewer)dialog.FindName("Preferences");
                        await Check(() => block.ActualWidth > 0 && block.Visibility == Visibility.Visible &&
                            viewport.ScrollableWidth < 1, $"Ambient settings fit at {width}");
                        if (DialogPresentation.Part(surface, "DialogGlow") is ArtworkGlow glow && !ProfileAppearance.Contrast.HighContrast)
                            await Check(() => Math.Abs(glow.ActualWidth - surface.ActualWidth) < 5 &&
                                Math.Abs(glow.ActualHeight - surface.ActualHeight) < 5, $"Ambient lighting reaches the dialog edges at {width}");
                        await Task.Delay(240);
                        await Save("settings-ambient", width, surface);
                        dialog.Search("");
                    }

                    await Capture("settings", surface, async () =>
                    {
                        await CaptureAmbient(1200);
                        foreach (var (key, name) in new[]
                        {
                            (LabelKey.SettingsColorTheme, "themes"),
                            (LabelKey.SettingsDetailsLayout, "details")
                        })
                        {
                            dialog.Search(UiStrings.Current[key]);
                            await Task.Delay(220);
                            var grid = (Grid)dialog.FindName(name == "themes" ? "ThemeCards" : "DetailsLayouts");
                            await Check(() => grid.ActualWidth > 0 && grid.Children.Cast<ChoiceButton>().Count(card => card.Selected) == 1,
                                $"The {name} picker displays one current selection");
                            await Save("settings-" + name, 1200, surface);
                            dialog.Search("");
                        }
                        foreach (var name in new[] { "Home", "Playback", "Profile", "Device", "Connections" })
                            await CaptureSection(name, 1200);
                        var tracking = (FrameworkElement)((Border)dialog.FindName("Tracker")).Child;
                        var trakt = (Button)tracking.FindName("Trakt");
                        var editor = (Border)DialogPresentation.Part(dialog, "Editor")!;
                        var invoke = (IInvokeProvider)new ButtonAutomationPeer(trakt).GetPattern(PatternInterface.Invoke);
                        invoke.Invoke();
                        await Check(() => editor.Visibility == Visibility.Visible && editor.ActualWidth > 0,
                            "Tracking opens the selected account editor");
                        await Task.Delay(200);
                        await Save("settings-tracking", 1200, surface);
                        invoke.Invoke();
                        await Check(() => editor.Visibility == Visibility.Collapsed, "Tracking collapses its editor");
                    }, async () =>
                    {
                        await CaptureAmbient(420);
                        await CaptureSection("Profile", 420);
                        await CaptureSection("Device", 420);
                        foreach (var (key, name, gridName) in new[]
                        {
                            (LabelKey.SettingsAppearanceDesktopNavigation, "navigation", "NavigationPicker"),
                            (LabelKey.SettingsColorTheme, "themes", "ThemeCards"),
                            (LabelKey.SettingsDetailsLayout, "details", "DetailsLayouts"),
                            (LabelKey.SettingsHomeLayout, "home", "HomeLayouts"),
                            (LabelKey.WindowsAppIcon, "device", "IconCards")
                        })
                        {
                            dialog.Search(UiStrings.Current[key]);
                            await Task.Delay(200);
                            var cards = (Grid)dialog.FindName(gridName);
                            var viewport = (ScrollViewer)dialog.FindName("Preferences");
                            await Check(() => cards.ActualWidth > 0 && viewport.ScrollableWidth < 1 &&
                                cards.Children.Cast<ChoiceButton>().All(card => card.ActualWidth > 0 &&
                                    card.ActualWidth <= cards.ActualWidth + 1),
                                $"Narrow {name} options reflow inside Settings");
                            if (gridName == "HomeLayouts")
                                await Check(() => cards.ColumnDefinitions.Count == 3 &&
                                    cards.Children.Cast<ChoiceButton>().Select(c => c.ActualHeight).Distinct().Count() == 1,
                                    "Narrow Home previews stay aligned when their captions wrap");
                            await Save("settings-" + name, 420, surface);
                        }
                    });
                }
                finally
                {
                    dialog.Hide();
                    await showing;
                    await model.Settings.SaveAsync(original);
                    ProfileAppearance.Apply(original);
                }
            }
            finally { model.Cancel(); }
        }

        async Task CheckGlow(ArtworkGlow glow, HomeView? home = null)
        {
            if (ProfileAppearance.Contrast.HighContrast)
            {
                await Check(() => glow.Visibility == Visibility.Collapsed && !glow.IsDrifting, $"{glow.Name} respects Windows contrast");
                return;
            }

            await Check(() => glow.Visibility == Visibility.Visible && glow.Children.Count > 0 &&
                !glow.IsHitTestVisible && !glow.IsDrifting, $"{glow.Name} stays static and decorative with reduced motion");
            try
            {
                DesktopMotion.Reduced = false;
                var animate = DesktopMotion.Enabled && root.XamlRoot.IsHostVisible;
                await Check(() => glow.IsDrifting == animate, $"{glow.Name} follows system motion settings");
                ProfileAppearance.Apply(new() { Ambient = new(Intensity: 43, Motion: false) });
                await Check(() => Math.Abs(glow.Opacity - .43) < .001 && !glow.IsDrifting && glow.Visibility == Visibility.Visible,
                    $"{glow.Name} supports static ambient lighting at the chosen intensity");
                ProfileAppearance.Apply(new() { Ambient = new(Enabled: false) });
                await Check(() => !glow.IsDrifting && glow.Visibility == Visibility.Collapsed,
                    $"{glow.Name} respects the master switch");
                ProfileAppearance.Apply(new());
                await Check(() => glow.IsDrifting == animate && glow.Visibility == Visibility.Visible,
                    $"{glow.Name} restores the default lighting");
                if (home != null)
                {
                    home.SetCovered(true);
                    await Check(() => !glow.IsDrifting, $"{glow.Name} stops while Home is covered");
                    home.SetCovered(false);
                    await Check(() => glow.IsDrifting == animate, $"{glow.Name} resumes when Home returns");
                }
                ProfileAppearance.ApplyContrast(role => role is UIElementType.Window or UIElementType.HighlightText
                    ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black);
                await Check(() => glow.Visibility == Visibility.Collapsed && !glow.IsDrifting, $"{glow.Name} disappears in contrast mode");
            }
            finally
            {
                DesktopMotion.Reduced = true;
                ProfileAppearance.Apply(new());
            }
            await Check(() => glow.Visibility == Visibility.Visible && !glow.IsDrifting, $"{glow.Name} restores the static gradient");
        }

        async Task Check(Func<bool> condition, string description)
        {
            for (var i = 0; i < 120 && !condition(); i++) await Task.Delay(25);
            if (!condition()) throw new InvalidOperationException(description);
            results.Add(description);
        }

        async Task Capture(string name, FrameworkElement view, Func<Task>? desktopChecks = null, Func<Task>? compactChecks = null)
        {
            var scale = root.XamlRoot.RasterizationScale;
            foreach (var (width, height) in new[] { (1200, 780), (420, 700) })
            {
                window.AppWindow.ResizeClient(new((int)(width * scale), (int)(height * scale)));
                await Task.Delay(450);
                await Check(() => Math.Abs(root.ActualWidth - width) <= 1 && Math.Abs(root.ActualHeight - height) <= 1,
                    $"{name} reaches the {width} × {height} viewport");
                if (name is "sign-in" or "guest")
                {
                    var page = (FrameworkElement)root.Children[0];
                    foreach (var key in name == "sign-in" ? new[] { "FormBox", "RevealButton", "ServerPicker" } :
                        new[] { "GuestVideo", "GuestProvider" })
                    {
                        var part = (FrameworkElement)page.FindName(key);
                        var bounds = part.TransformToVisual(root).TransformBounds(new(0, 0, part.ActualWidth, part.ActualHeight));
                        if (bounds.Width <= 0 || bounds.Height <= 0 || bounds.X < -1 || bounds.Y < -1 ||
                            bounds.Right > width + 1 || bounds.Bottom > height + 1)
                            throw new InvalidOperationException($"{key} does not fit the {width} × {height} preview. Bounds {bounds}.");
                    }
                }
                await Save(name, width, view);
                if (width == 1200 && desktopChecks != null) await desktopChecks();
                if (width == 420 && compactChecks != null) await compactChecks();
            }
        }

        async Task Save(string name, int width, FrameworkElement view)
        {
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(view);
            var file = $"{name}-{width}.png";
            await Integration.UpdatesDialog.SaveImage(bitmap, Path.Combine(output.FullName, file));
            results.Add($"{file} {bitmap.PixelWidth} × {bitmap.PixelHeight}");
        }
    }
}
