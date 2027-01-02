using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Windows.Integration;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    internal static async Task CheckNavigationAsync(Window window, List<string> results)
    {
        Environment.SetEnvironmentVariable("NUVIO_TEST_PROFILE", Guid.NewGuid().ToString("N"));
        var directory = DesktopServices.ProfileRoot();
        using var services = new DesktopServices();
        var profile = services.ForGuest(null);
        var model = new HomeViewModel(profile.Library, profile.Catalog, profile.Saved, profile.Settings, profile.Sync,
            profile.NextUp, [], null, "Test", profile.Tracking, profile.Collections);
        var host = new HomeView(model, window.AppWindow.Id)
        {
            Width = 1268, Height = 680,
            FlowDirection = UiStrings.Current.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Loaded += (_, _) => ready.TrySetResult();
        var search = new TitleBarSearchBox { Width = 360, FlowDirection = host.FlowDirection };
        var query = (TextBox)search.FindName("Query");
        search.SetTarget(host);
        host.BackChanged += () => search.SetTarget(host);
        host.Avatar.HorizontalAlignment = HorizontalAlignment.Right;
        host.Avatar.VerticalAlignment = VerticalAlignment.Top;
        window.Content = new Grid { FlowDirection = host.FlowDirection, Children = { host, host.Avatar, search } };
        window.Activate();
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Settle();
            var shortcut = (Border)search.FindName("Shortcut");
            var halo = (Border)search.FindName("FocusHalo");
            var magnifier = (FontIcon)search.FindName("Magnifier");
            host.Full.Focus(FocusState.Programmatic);
            await Settle();
            Check(query.Background == Brush("CinematicSurface") && query.BorderBrush == Brush("CinematicStroke") &&
                halo.Opacity == 0 && !halo.IsHitTestVisible && !magnifier.IsHitTestVisible,
                "The search field uses the live navigation surface and leaves pointer input with the editor");
            Check(shortcut.Visibility == Visibility.Visible && !shortcut.IsHitTestVisible &&
                new TextBoxAutomationPeer(query).GetAcceleratorKey() == "Ctrl+F",
                "The empty search shows its keyboard shortcut without intercepting clicks");
            search.Width = 180;
            await Settle();
            Check(shortcut.Visibility == Visibility.Collapsed &&
                new TextBoxAutomationPeer(query).GetName() == host.SearchPlaceholder,
                "Compact search keeps the full accessible name and makes room for the query");
            search.Width = 360;
            await Settle();
            var desktop = TitleBarLayout.SearchBounds(1268, 64, 1066);
            var compact = TitleBarLayout.SearchBounds(376, 56, 174);
            Check(desktop.X + desktop.Width / 2 == 634 && desktop.Width == 480 &&
                compact.X >= 56 && compact.Width > 100 && compact.X + compact.Width <= 174,
                "Title-bar search centers on the window and fits between Back and the profile at compact widths");
            var desktopTabs = host.Tabs.ActualWidth;
            var fullscreen = Bounds(host.Full);
            Check(host.Navigation.ActualWidth == host.ActualWidth && host.HomeLabel.Visibility == Visibility.Visible &&
                host.HeaderCommands is { ShowSearchButton: true } slot &&
                Math.Abs(Center(host.NavigationSurface).X - host.ActualWidth / 2) < 1 &&
                host.LaunchSearch.Visibility == Visibility.Visible && host.HeaderSettings.Visibility == Visibility.Visible &&
                Bounds(host.UtilitySurface).Left < Bounds(host.LaunchSearch).Left &&
                Bounds(host.LaunchSearch).Right <= Bounds(host.HeaderSettings).Left && Bounds(host.HeaderSettings).Right <= fullscreen.Left &&
                fullscreen.Right + host.Avatar.Width <= host.ActualWidth - slot.ProfileInset && host.Avatar.ActualWidth == 48 &&
                host.Brand.Visibility == Visibility.Visible && ClearOfCommands() && MarkerAligned(),
                "Desktop search, tabs, fullscreen and profile have separate slots beside the wordmark");
            Check(host.BrandSurface.Background == null && host.BrandSurface.BorderBrush == null &&
                host.NavigationSurface.Background == Brush("ArtworkGlass") &&
                host.NavigationSurface.BorderBrush == Brush("ArtworkRim") &&
                host.UtilitySurface.Background == host.NavigationSurface.Background &&
                host.PagerSurface.Background == host.NavigationSurface.Background &&
                host.SelectionMarker.Background == Brush(ProfileAppearance.Contrast.HighContrast ? "Selection" : "CinematicAccent") &&
                host.HomeGlyph.Fill == Brush(ProfileAppearance.Contrast.HighContrast ? "SelectionForeground" : "CinematicInk"),
                "The selected destination uses live surface, highlight and icon brushes");
            CheckFullscreen();
            CheckNavigationHovers("Top bar");
            DesignGallery.CheckHover(host.Avatar, "Profile", Check);
            DesignGallery.CheckHover(query, "Search field", Check);
            Check(host.HomeGlyph.Fill != null && host.DiscoverGlyph.Fill == null && host.LibraryGlyph.Fill == null &&
                host.SidebarSettings.Visibility == Visibility.Collapsed && host.HasSettingsButton,
                "The active icon is filled and Settings is in the desktop header");
            Check(new ButtonAutomationPeer(host.Avatar).GetName() == model.ProfileMenuLabel &&
                model.ProfileMenuLabel.Contains(UiStrings.Current[LabelKey.WindowsProfileMenu], StringComparison.Ordinal) &&
                new ButtonAutomationPeer(host.SearchTab).GetName() == UiStrings.Current[LabelKey.ComposeSearchDiscoverTitle],
                "Localized accessible names");
            var metrics = new TitleBarLayout();
            Check(metrics.MeasureCaption(0, 216, 72, 1.5) && !metrics.MeasureCaption(0, 0, 0, 1)
                && metrics.Metrics == (0, 144, 48), "A minimized caption retains its last logical dimensions");
            var searchHeight = TitleBarLayout.SearchHeight(1);
            Check(searchHeight == 42 && TitleBarLayout.PlaceSearch(296, 56, 94, 48, searchHeight) == (12, 52, 272, true) &&
                TitleBarLayout.PlaceSearch(1268, 64, 1066, 48, TitleBarLayout.SearchHeight(2)).Below &&
                TitleBarLayout.PlaceSearch(1268, 64, 1066, 48, searchHeight) == (394, 3, 480, false),
                "Small windows and large text keep an editable field below caption buttons");
            static bool Selected(ChoiceButton button) => ((ISelectionItemProvider)FrameworkElementAutomationPeer
                .CreatePeerForElement(button).GetPattern(PatternInterface.SelectionItem)).IsSelected;
            Check(Selected(host.HomeTab) && !Selected(host.SearchTab) && !Selected(host.LibraryTab),
                "UI Automation exposes the active destination");
            Check(!host.CanGoBack, "Home has no back destination");
            await CheckSelectionMotion(false);
            var idleSize = query.ActualSize;
            await Invoke(host.LaunchSearch);
            Check(host.CanGoBack && Selected(host.SearchTab) && !Selected(host.HomeTab) && host.active == host.SearchTab && query.FocusState != FocusState.Unfocused &&
                host.HeaderCommands is { ShowSearchButton: false } && host.LaunchSearch.Visibility == Visibility.Collapsed &&
                host.Tabs.ActualWidth == desktopTabs && host.Avatar.ActualWidth == 48 && Bounds(host.Full) == fullscreen &&
                MarkerAligned() && host.DiscoverGlyph.Fill != null && host.HomeGlyph.Fill == null &&
                host.Library.Margin.Top >= host.Navigation.Margin.Top + host.Navigation.ActualHeight,
                $"Discover focuses the title-bar query ({host.Navigation.ActualWidth})");
            Check(shortcut.Visibility == Visibility.Collapsed, "The shortcut clears when search receives focus");
            query.Text = "example";
            await Settle();
            var accent = !ProfileAppearance.Contrast.HighContrast;
            Check(query.ActualSize == idleSize && halo.Opacity == (accent ? 1 : 0) &&
                magnifier.Foreground == Brush(accent ? "CinematicAccent" : "SecondaryText") &&
                DialogPresentation.Part(query, "DeleteButton") is Button { Visibility: Visibility.Visible },
                "Focus highlights the fixed search field and typing reveals WinUI's Clear button");
            var clear = (Button)DialogPresentation.Part(query, "DeleteButton")!;
            var circle = (Border)DialogPresentation.Part(clear, "ClearSurface")!;
            var glyph = (FontIcon)DialogPresentation.Part(clear, "ClearGlyph")!;
            var hit = Bounds(clear);
            var cross = Bounds(glyph);
            foreach (var state in new[] { "PointerOver", "Pressed", "Normal" })
            {
                var changed = VisualStateManager.GoToState(clear, state, false);
                query.UpdateLayout();
                Check(changed && circle.Opacity == (state == "Normal" ? 0 : 1) &&
                    circle.ActualWidth == circle.ActualHeight && circle.CornerRadius.TopLeft * 2 >= circle.ActualWidth &&
                    circle.ActualWidth > 0 && circle.ActualWidth < Math.Min(hit.Width, hit.Height) &&
                    Math.Abs(Center(circle).X - Center(glyph).X) <= 1 && Math.Abs(Center(circle).Y - Center(glyph).Y) <= 1 &&
                    Bounds(clear) == hit && Bounds(glyph) == cross && query.ActualSize == idleSize,
                    $"Search Clear keeps an inset circle, centered glyph and full hit target in {state}");
            }
            await Invoke(clear);
            Check(query.Text == "" && host.SearchText == "" && query.FocusState != FocusState.Unfocused &&
                clear.Visibility == Visibility.Collapsed, "Native Clear empties search and keeps the editor focused");
            query.Text = "example";
            await Settle();
            host.Full.Focus(FocusState.Programmatic);
            await Settle();
            Check(shortcut.Visibility == Visibility.Collapsed && halo.Opacity == 0 && query.ActualSize == idleSize,
                "A query keeps the editing area after focus moves away");
            Check(host.SearchText == "example" && host.Discover.Visibility == Visibility.Collapsed,
                "A catalog query replaces Discover filters with search results");
            await Invoke(host.SearchTab);
            Check(query.Text == "" && host.Discover.Visibility == Visibility.Visible,
                "Selecting Discover again clears the query and brings back the filters");
            await Invoke(host.LibraryTab);
            Check(host.active == host.LibraryTab && MarkerAligned() && host.LibraryTools.Visibility == Visibility.Visible &&
                query.PlaceholderText == UiStrings.Current[LabelKey.WindowsSearchLibrary] &&
                host.LibraryEmpty.Visibility == Visibility.Visible && host.BrowseTitles.Visibility == Visibility.Visible,
                "An empty Library keeps actions and a way to find titles accessible");
            await CheckLibrarySources();
            host.GoBack();
            Check(!host.CanGoBack && host.active == host.HomeTab, "Back from Library returns to Home");
            host.Full.Focus(FocusState.Programmatic);
            await Settle();
            Check(host.active == host.HomeTab && host.Tabs.ActualWidth == desktopTabs && MarkerAligned(),
                "Back restores the Home marker and moving focus keeps the row still");

            // A 430-DIP window with a 138-DIP caption button strip and a 48-DIP profile
            // fits inline search only if it borrows the space needed by Back.
            (double X, double Y, double Width, bool Below) NarrowSearch() =>
                TitleBarLayout.PlaceSearch(430, 8 + MainWindow.SearchBackWidth(host, 48), 236, 48, searchHeight);
            var beforeTyping = NarrowSearch();
            query.Focus(FocusState.Keyboard);
            query.Text = "e";
            await Settle();
            Check(host.CanGoBack && host.SearchText == "e" && beforeTyping.Below && NarrowSearch() == beforeTyping,
                "Typing the first character on Home keeps narrow search and the page inset in place");
            host.GoBack();
            await Settle();

            var browsing = MainWindow.CaptionControls(host, host);
            host.Avatar.Focus(FocusState.Keyboard);
            await Settle();
            Check(host.Avatar.FocusState == FocusState.Keyboard && host.Tabs.ActualWidth == desktopTabs,
                "Keyboard focus on the profile leaves the three navigation tabs still");
            await Invoke(host.Avatar);
            Check(host.Avatar.Flyout.IsOpen && host.Avatar.SettingsItem.Visibility == Visibility.Collapsed,
                "The profile menu omits Settings when the header already shows it");
            foreach (var item in ((MenuFlyout)host.Avatar.Flyout).Items.OfType<MenuFlyoutItem>()
                         .Where(item => item.IsEnabled && item.Visibility == Visibility.Visible))
                DesignGallery.CheckHover(item, $"Profile menu {item.Name}", Check);
            await CheckProfileMenu();
            host.DeviceSettings = () => new(new WindowsPreferences(Icon: WindowIcon.RoseGold), _ => null);
            host.CreateUpdates = () => new Integration.UpdatesPanel(services.Updates, false, inline: true);
            await Invoke(host.HeaderSettings);
            var dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(host.XamlRoot)
                .Select(popup => FindSettings(popup.Child)).FirstOrDefault(candidate => candidate != null)
                ?? throw new InvalidOperationException("Opening Settings through the header failed.");
            var choices = ((Grid)dialog.FindName("NavigationPicker")).Children.Cast<ChoiceButton>().ToArray();
            var caption = (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];
            var modal = caption.DialogSearch ?? throw new InvalidOperationException("Settings has no title-bar search.");
            Check(ReferenceEquals(modal.Page, dialog) && modal.Field.IsLoaded && modal.Field != search,
                "Settings hosts a separate search field inside the modal focus scope");
            var inSettings = MainWindow.CaptionControls(host, modal.Page);
            Check(!browsing.ShowSearch && browsing.Profile != null && inSettings.ShowSearch &&
                inSettings.Profile == browsing.Profile,
                "Settings shows its editor while the desktop profile stays in the same Home control group");
            modal.Field.SetTarget(modal.Page);
            var settingsQuery = (TextBox)modal.Field.FindName("Query");
            settingsQuery.Text = UiStrings.Current[LabelKey.ComposeNavSearch];
            await Settle();
            Check(dialog.SearchText == settingsQuery.Text && host.SearchText == "",
                "Typing in Settings leaves the browsing query untouched");
            settingsQuery.Text = "";
            await Settle();
            Check(choices.Length == 2 && choices[0].Selected && !choices[1].Selected, "Appearance exposes both layouts");
            await Invoke(choices[1]);
            var device = ((StackPanel)dialog.FindName("Links")).Children.OfType<ChoiceButton>()
                .Single(link => Equals(link.Tag, "DeviceSection"));
            var picker = (ComboBox)dialog.FindName("SectionPicker");
            if (picker.Visibility == Visibility.Visible) picker.SelectedItem = device.Content;
            else await Invoke(device);
            await Settle();
            var updates = (Border)dialog.FindName("UpdatesHost");
            var updateOptions = (Button)dialog.FindName("UpdateOptions");
            await Invoke(updateOptions);
            Check(ReferenceEquals(caption.DialogSearch?.Page, dialog) && ReferenceEquals(caption.DialogSearch?.Field, modal.Field) &&
                updates.Visibility == Visibility.Visible && updates.Child is Integration.UpdatesPanel { IsLoaded: true, IsBusy: false },
                "Update options expand in the same Settings dialog and are ready to use");
            await Invoke(updateOptions);
            Check(updates.Visibility == Visibility.Collapsed, "Update options collapse without leaving On this PC");

            dialog.Search("tray");
            dialog.SubmitSearch();
            await Settle();
            Check(((StackPanel)dialog.FindName("WindowsPanel")).Visibility == Visibility.Visible &&
                ((ToggleSwitch)dialog.FindName("Tray")).FocusState != FocusState.Unfocused && dialog.SearchText == "tray",
                "Searching for tray reveals and focuses the inline Windows switch");
            var channel = UiStrings.Current[LabelKey.UpdatesChannelTitle];
            dialog.Search(channel);
            dialog.SubmitSearch();
            await Settle();
            Check(updates.Visibility == Visibility.Visible && updates.Child is FrameworkElement panel &&
                ((ComboBox)panel.FindName("Channel")).FocusState != FocusState.Unfocused && dialog.SearchText == channel,
                "Release channel search reveals and focuses the inline channel picker");
            Check(ReferenceEquals(caption.DialogSearch?.Page, dialog) && ReferenceEquals(caption.DialogSearch?.Field, modal.Field) &&
                choices[1].Selected && !choices[0].Selected && model.Settings.Current.DesktopNavigation == DesktopNavigationLayout.TopBar,
                "Searching device options keeps the original search field and unsaved profile changes");
            dialog.Search("");
            await Invoke((Button)DialogPresentation.Part(dialog, "PrimaryButton")!);
            await host.DialogClosed.WaitAsync(TimeSpan.FromSeconds(5));
            await Settle();
            Check(caption.DialogSearch == null && search.IsLoaded, "Closing Settings releases the modal search field");
            Check(model.Settings.Current.DesktopNavigation == DesktopNavigationLayout.Sidebar,
                "Save applies the selected layout");
            Check(host.HeaderCommands == null && host.Navigation.ActualWidth == SidebarWidth && host.Tabs.Orientation == Orientation.Vertical &&
                host.Brand.Visibility == Visibility.Collapsed && MarkerAligned() &&
                host.SidebarSettings.Visibility == Visibility.Visible && host.Avatar.ActualWidth == 48,
                $"Sidebar preference takes effect in place ({host.Navigation.ActualWidth})");
            CheckFullscreen();
            CheckNavigationHovers("Sidebar");
            await CheckSelectionMotion(true);
            await CheckSettingsFocus(caption);
            await CheckSettingsSources(caption);
            Check(host.HomeTab.Focus(FocusState.Keyboard) && host.HomeTab.FocusState == FocusState.Keyboard &&
                host.HomeTab.UseSystemFocusVisuals && MarkerAligned(),
                "Keyboard focus stays distinct from the borderless selection");
            if (!ProfileAppearance.Contrast.HighContrast)
            {
                var template = (FrameworkElement)VisualTreeHelper.GetChild(host.HomeTab, 0);
                var wash = (Grid)template.FindName("Wash");
                Check(VisualStateManager.GoToState(host.HomeTab, "PointerOver", false) && wash.Opacity > 0 &&
                    wash.Children.OfType<Border>().All(b => b.BorderThickness == default ||
                        b.BorderBrush is SolidColorBrush { Color.A: 0 }),
                    "Hover brightens the selected tab without adding a second outline");
                VisualStateManager.GoToState(host.HomeTab, "Normal", false);
            }
            await Invoke(host.LibraryTab);
            Check(MarkerAligned() && host.LibraryGlyph.Fill != null && host.HomeGlyph.Fill == null,
                "The sidebar marker and filled icon follow Library on the vertical axis");
            var rail = Bounds(host.NavigationSurface);
            Check(rail.Left >= 0 && rail.Right <= SidebarWidth && Bounds(host.LibraryTab).Bottom <= Bounds(host.SidebarSettings).Top &&
                Bounds(host.SidebarSettings).Bottom <= Bounds(host.Full).Top && Bounds(host.Full).Bottom <= rail.Bottom &&
                Bounds(host.Full).Left >= rail.Left && Bounds(host.Full).Right <= rail.Right,
                $"Sidebar Settings and fullscreen stay in the rail clear of shelf actions " +
                $"(rail {rail}, settings {Bounds(host.SidebarSettings)}, fullscreen {Bounds(host.Full)})");
            host.Width = 296;
            await Settle();
            Check(host.HeaderCommands == null && host.Tabs.Orientation == Orientation.Horizontal && host.HomeTab.ActualWidth >= 40 &&
                !host.HasSettingsButton && host.HomeLabel.Visibility == Visibility.Collapsed &&
                host.Brand.Width == 28 && ClearOfCommands() && MarkerAligned(),
                "Compact windows keep the mark, three targets and fullscreen separate");
            Check(MainWindow.CaptionControls(host, host) is { Profile: null, ShowSearch: true },
                "Compact navigation keeps the editor and profile in the caption");
            CheckNavigationHovers("Compact bar");
            host.Width = 1024;
            await Settle();
            Check(host.Navigation.ActualWidth == SidebarWidth && host.Tabs.Orientation == Orientation.Vertical && MarkerAligned(),
                "Returning to desktop width preserves the selected layout");
            host.Height = 208;
            await Settle();
            Check(host.Tabs.Orientation == Orientation.Horizontal && MarkerAligned() && ClearOfCommands(),
                "A short window falls back to the row without losing the current selection");
            host.Width = 900;
            var fieldHeight = TitleBarLayout.SearchHeight(2);
            var field = TitleBarLayout.PlaceSearch(host.Width, 16, 660, 48, fieldHeight);
            var editorInset = field.Y + fieldHeight + 4;
            host.HomeTab.Focus(FocusState.Keyboard);
            foreach (var clientHeight in new[] { 288, 320, 347, 348, 320 })
            {
                var fits = clientHeight >= 348;
                for (var pass = 0; pass < 4; pass++)
                {
                    host.SetSidebarAvailableHeight(clientHeight - editorInset);
                    host.Height = clientHeight - (MainWindow.CaptionControls(host, host).ShowSearch ? editorInset : 48);
                    host.UpdateLayout();
                    Check(field.Below && host.UsesSidebar == fits && host.HomeTab.FocusState == FocusState.Keyboard &&
                        (host.Tabs.Orientation == Orientation.Vertical) == fits,
                        $"200% search fits a stable layout at 900 × {clientHeight} on pass {pass + 1}");
                }
            }
        }
        finally
        {
            model.Cancel();
            window.Content = null;
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        global::Windows.Foundation.Rect Bounds(FrameworkElement item) =>
            item.TransformToVisual(host).TransformBounds(new(0, 0, item.ActualWidth, item.ActualHeight));

        global::Windows.Foundation.Point Center(FrameworkElement item) =>
            item.TransformToVisual(host).TransformPoint(new(item.ActualWidth / 2, item.ActualHeight / 2));

        bool MarkerAligned() =>
            host.SelectionMarker.BorderThickness == default &&
            host.SelectionMarker.CornerRadius == host.active.CornerRadius &&
            Math.Abs(Center(host.SelectionMarker).Y - Center(host.active).Y) <= 1 &&
            Math.Abs(Center(host.SelectionMarker).X - Center(host.active).X) <= 1 &&
            host.SelectionMarker.ActualWidth == host.active.ActualWidth &&
            host.SelectionMarker.ActualHeight == host.active.ActualHeight;

        async Task CheckSettingsFocus(TitleBarLayout caption)
        {
            await Invoke(host.Avatar);
            Check(host.Avatar.SettingsItem.Visibility == Visibility.Collapsed, "The sidebar gear replaces the Settings menu entry");
            host.Avatar.Flyout.Hide();
            await Settle();
            var desktopWidth = host.Width;
            foreach (var opener in new Button[] { host.SidebarSettings, host.Avatar })
            foreach (var input in new[] { FocusState.Pointer, FocusState.Keyboard })
            {
                host.Width = opener == host.Avatar ? 580 : desktopWidth;
                await Settle();
                opener.Focus(input);
                await Invoke(opener);
                if (opener == host.Avatar)
                {
                    Check(host.Avatar.SettingsItem.Visibility == Visibility.Visible && host.Avatar.SettingsItem.ActualWidth > 0,
                        "The profile menu provides Settings in compact mode");
                    host.Avatar.SettingsItem.Focus(input);
                    new MenuFlyoutItemAutomationPeer(host.Avatar.SettingsItem).Invoke();
                    await Settle();
                }
                var settings = caption.DialogSearch?.Page as SettingsDialog
                    ?? throw new InvalidOperationException("Settings did not open for focus checks.");
                Check(MainWindow.CaptionControls(host, settings) is { Profile: null, ShowSearch: true },
                    "Settings leaves the profile in the caption for compact and sidebar navigation");
                // Match keyboard dismissal after interacting with a Settings control.
                DialogPresentation.Part(settings, "CloseButton")!.Focus(FocusState.Keyboard);
                settings.Hide();
                await host.DialogClosed.WaitAsync(TimeSpan.FromSeconds(5));
                await Settle();
                Check(opener.FocusState == input && opener.UseSystemFocusVisuals && !host.Avatar.Flyout.IsOpen,
                    $"Dismissing Settings restores {input} focus to {(opener == host.Avatar ? "Profile" : "the sidebar")} (got {opener.FocusState})");
            }
            host.Width = desktopWidth;
            await Settle();
        }

        async Task CheckSettingsSources(TitleBarLayout caption)
        {
            var requests = new List<string>();
            host.ProviderRequested += () => requests.Add("Provider");
            host.PluginsRequested += () => requests.Add("Plugins");
            host.ServersRequested += () => requests.Add("Servers");
            foreach (var name in new[] { "Provider", "Plugins", "Servers" })
            {
                await Invoke(host.SidebarSettings);
                var settings = caption.DialogSearch?.Page as SettingsDialog
                    ?? throw new InvalidOperationException("Sidebar Settings did not open.");
                settings.Search(UiStrings.Current[LabelKey.ComposePlayerSources]);
                var action = (Button)settings.FindName(name);
                Check(action.Visibility == Visibility.Visible && new ButtonAutomationPeer(action).GetName() == action.Content.ToString(),
                    $"Sources search exposes the localized {name} command");
                await Invoke(action);
                await host.DialogClosed.WaitAsync(TimeSpan.FromSeconds(5));
                Check(requests is [var requested] && requested == name && caption.DialogSearch == null,
                    $"Settings closes and opens {name} once");
                requests.Clear();
            }
        }

        async Task CheckProfileMenu()
        {
            var menu = (MenuFlyout)host.Avatar.Flyout;
            var visible = menu.Items.Where(item => item.Visibility == Visibility.Visible).ToArray();
            Check(visible is [MenuFlyoutItem { Name: "ProfileHeader", IsEnabled: false, IsTabStop: false },
                MenuFlyoutSeparator, MenuFlyoutItem { Name: "CalendarLink" }, MenuFlyoutItem { Name: "DownloadsLink" },
                MenuFlyoutItem { Name: "CloudLink" }, MenuFlyoutSeparator,
                MenuFlyoutItem { Name: "SignOut" }] && ((MenuFlyoutItem)visible[0]).Text == model.ProfileName
                && ((MenuFlyoutItem)visible[^1]).Text == UiStrings.Current[LabelKey.WindowsBackToSignIn],
                "Guest Profile shows the current identity, media shortcuts and Back to sign in");
            var requests = 0;
            host.CloudRequested += () => requests++;
            new MenuFlyoutItemAutomationPeer((MenuFlyoutItem)visible[4]).Invoke();
            await Settle();
            Check(requests == 1 && !menu.IsOpen, "Cloud library opens directly from Profile");
            host.SetCovered(true);
            await Invoke(host.Avatar);
            Check(host.Avatar.SettingsItem.Visibility == Visibility.Visible,
                "Secondary pages keep Settings available through Profile");
            menu.Hide();
            host.SetCovered(false);
            await Settle();
        }

        async Task CheckLibrarySources()
        {
            var more = (Button)host.LibraryTools.FindName("More");
            await Invoke(more);
            var menu = (MenuFlyout)more.Flyout;
            var sources = menu.Items.OfType<MenuFlyoutSubItem>().Single();
            var expected = new[] { LabelKey.ComposeSettingsPageAddons, LabelKey.ComposeSettingsPagePlugins,
                LabelKey.ComposeSettingsPageMediaServers, LabelKey.SettingsDebridCloudLibrary };
            Check(sources.Text == UiStrings.Current[LabelKey.ComposePlayerSources] &&
                sources.Items.Cast<MenuFlyoutItem>().Select(item => item.Text).SequenceEqual(expected.Select(key => UiStrings.Current[key])),
                "Library keeps Add-ons, Plugins, Media servers and Cloud library under Sources");
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sources);
            ((IExpandCollapseProvider)peer.GetPattern(PatternInterface.ExpandCollapse)).Expand();
            await Settle();
            Check(sources.Items.All(item => item.IsLoaded && item.ActualHeight >= 40),
                "The Sources submenu opens with all four commands");
            var requests = 0;
            host.ProviderRequested += () => requests++;
            new MenuFlyoutItemAutomationPeer((MenuFlyoutItem)sources.Items[0]).Invoke();
            await Settle();
            Check(requests == 1 && !menu.IsOpen, "Add-ons closes the Library menu and requests the provider editor once");
        }

        async Task CheckSelectionMotion(bool side)
        {
            if (!DesktopMotion.EffectsEnabled) return;
            var bounds = Bounds(host.HomeTab);
            var surface = host.NavigationSurface;
            var light = host.navigationLight;
            try
            {
                host.ShowPage(host.LibraryTab);
                var forward = host.selectionMotion ?? throw new InvalidOperationException("Missing selection animation");
                forward.Pause();
                forward.Seek(TimeSpan.FromMilliseconds(65));
                await Task.Delay(70);
                var stretch = host.SelectionStretch;
                Check((side ? stretch.ScaleY > 1 && stretch.ScaleX < 1 : stretch.ScaleX > 1 && stretch.ScaleY < 1)
                    && Bounds(host.HomeTab) == bounds, "Only the selection stretches along its axis of travel");
                Check(host.DiscoverGlyph.Stroke is LinearGradientBrush { GradientStops.Count: 4 } &&
                    (side || host.SearchLabel.Foreground is LinearGradientBrush),
                    "The intermediate tab tracks the passing highlight without changing its selection");
                host.ShowPage(host.HomeTab);
                Check(host.selectionMotion != null && host.selectionMotion != forward,
                    "A quick reversal replaces the outgoing selection animation");
                light.Follow(new(20, 20));
                light.Follow(new(25, 25), pressed: true);
                var reflection = ElementCompositionPreview.GetElementChildVisual(surface);
                Check(DesktopMotion.SystemSettings.AdvancedEffectsEnabled
                        ? reflection is ShapeVisual { Shapes.Count: 1 } shape &&
                            shape.Shapes[0] is CompositionSpriteShape { FillBrush: CompositionRadialGradientBrush fill } &&
                            fill.EllipseCenter == new System.Numerics.Vector2(25, 25)
                        : reflection == null, "One local reflection follows input only with transparency enabled");
                DesktopMotion.Reduced = true;
                light.Follow(new(20, 20), pressed: true);
                host.UpdateLayout();
                Check(host.selectionMotion == null && stretch.ScaleX == 1 && stretch.ScaleY == 1 && MarkerAligned() &&
                    host.DiscoverGlyph.Stroke == Brush("PrimaryText") && host.HomeLabel.Foreground == Brush("CinematicInk") &&
                    ElementCompositionPreview.GetElementChildVisual(surface) == null,
                    "Reducing motion immediately settles a reversal and disables glass reflections");
            }
            finally { DesktopMotion.Reduced = false; }
            await Settle();
        }

        void CheckNavigationHovers(string layout)
        {
            DesignGallery.CheckHovers(host.Navigation, layout, Check);
            Check(MarkerAligned(), $"{layout} keeps the marker aligned after hovering over its commands");
        }

        void CheckFullscreen()
        {
            var bounds = Bounds(host.Full);
            foreach (var enabled in new[] { true, false })
            {
                host.SetFullscreen(enabled);
                host.UpdateLayout();
                var icon = enabled ? host.ExitFull : host.EnterFull;
                var other = enabled ? host.EnterFull : host.ExitFull;
                var label = UiStrings.Current[enabled ? LabelKey.ActionExitFullscreen : LabelKey.TrailerEnterFullscreen];
                Check(icon.Visibility == Visibility.Visible && other.Visibility == Visibility.Collapsed &&
                    icon.Stroke == host.SidebarSettings.Foreground && icon.StrokeThickness == host.HomeGlyph.StrokeThickness &&
                    Math.Abs(Center(icon).X - Center(host.Full).X) <= 1 &&
                    Math.Abs(Center(icon).Y - Center(host.Full).Y) <= 1 && Bounds(host.Full) == bounds &&
                    new ButtonAutomationPeer(host.Full).GetName() == label && ToolTipService.GetToolTip(host.Full) as string == label,
                    $"{label} keeps the navigation icon centered, correctly labeled and aligned with its neighbors");
            }
        }

        bool ClearOfCommands()
        {
            var tabs = Bounds(host.NavigationSurface);
            var brand = Bounds(host.BrandSurface);
            var full = Bounds(host.UtilitySurface);
            // TransformToVisual(host) returns the host's logical coordinates, even in RTL.
            return brand.Right <= tabs.Left && tabs.Right <= full.Left;
        }

        static SettingsDialog? FindSettings(DependencyObject root)
        {
            if (root is SettingsDialog dialog) return dialog;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                if (FindSettings(VisualTreeHelper.GetChild(root, i)) is { } match) return match;
            return null;
        }

        async Task Settle()
        {
            await Task.Delay(450);
            host.UpdateLayout();
        }
        async Task Invoke(Button target)
        {
            var peer = new ButtonAutomationPeer(target);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Settle();
        }
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException(name);
            results.Add(name);
        }
    }
}
