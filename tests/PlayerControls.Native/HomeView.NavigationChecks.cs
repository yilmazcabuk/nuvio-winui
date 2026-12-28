using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Localization;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;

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
            host.Full.Focus(FocusState.Programmatic);
            await Settle();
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
                Math.Abs(Center(host.Tabs).X - host.ActualWidth / 2) < 1 && host.Avatar.ActualWidth == 48 &&
                host.Brand.Visibility == Visibility.Visible && ClearOfCommands() && MarkerAligned(),
                "Desktop tabs center between the wordmark and fullscreen with the selected fill behind Home");
            Check(host.TabSurface.Background == Brush("GlassRegular") && query.Background == Brush("GlassQuiet") &&
                Math.Abs(host.TabSurface.ActualWidth - host.Tabs.ActualWidth - 12) <= 1 &&
                host.TabSurface.ActualHeight == 52 && host.SelectionMarker.ActualHeight == host.HomeTab.ActualHeight &&
                Math.Abs(host.SelectionMarker.ActualWidth - host.HomeTab.ActualWidth) <= 1,
                "The glass navigation group keeps a six-unit inset around its full-size selected segment");
            Check(host.HomeGlyph.Fill != null && host.DiscoverGlyph.Fill == null && host.LibraryGlyph.Fill == null &&
                host.SidebarSettings.Visibility == Visibility.Collapsed && host.Avatar.SettingsItem.Visibility == Visibility.Visible,
                "The active icon is filled and Settings is in the profile menu");
            Check(new ButtonAutomationPeer(host.Avatar).GetName() == model.ProfileMenuLabel &&
                model.ProfileMenuLabel.Contains(UiStrings.Current[LabelKey.WindowsProfileMenu], StringComparison.Ordinal) &&
                new ButtonAutomationPeer(host.SearchTab).GetName() == UiStrings.Current[LabelKey.ComposeSearchDiscoverTitle],
                "Localized accessible names");
            var metrics = new TitleBarLayout();
            Check(metrics.MeasureCaption(0, 216, 72, 1.5) && !metrics.MeasureCaption(0, 0, 0, 1)
                && metrics.Metrics == (0, 144, 48), "A minimized caption retains its last logical dimensions");
            Check(TitleBarLayout.PlaceSearch(296, 56, 94, 48, 32) == (12, 52, 272, true) &&
                TitleBarLayout.PlaceSearch(1268, 64, 1066, 48, 54).Below &&
                !TitleBarLayout.PlaceSearch(1268, 64, 1066, 48, 32).Below,
                "Small windows and large text keep an editable field below caption buttons");
            static bool Selected(ChoiceButton button) => ((ISelectionItemProvider)FrameworkElementAutomationPeer
                .CreatePeerForElement(button).GetPattern(PatternInterface.SelectionItem)).IsSelected;
            Check(Selected(host.HomeTab) && !Selected(host.SearchTab) && !Selected(host.LibraryTab),
                "UI Automation exposes the active destination");
            Check(!host.CanGoBack, "Home has no back destination");
            await Invoke(host.SearchTab);
            Check(host.CanGoBack && Selected(host.SearchTab) && !Selected(host.HomeTab) && host.active == host.SearchTab && query.FocusState != FocusState.Unfocused &&
                host.Tabs.ActualWidth == desktopTabs && host.Avatar.ActualWidth == 48 && Bounds(host.Full) == fullscreen &&
                MarkerAligned() && host.DiscoverGlyph.Fill != null && host.HomeGlyph.Fill == null &&
                host.Library.Margin.Top >= host.Navigation.Margin.Top + host.Navigation.ActualHeight,
                $"Discover focuses the title-bar query ({host.Navigation.ActualWidth})");
            Check(shortcut.Visibility == Visibility.Collapsed, "The shortcut clears when search receives focus");
            query.Text = "example";
            await Settle();
            host.Full.Focus(FocusState.Programmatic);
            await Settle();
            Check(shortcut.Visibility == Visibility.Collapsed, "A query keeps the editing area after focus moves away");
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
            host.GoBack();
            Check(!host.CanGoBack && host.active == host.HomeTab, "Back from Library returns to Home");
            host.Full.Focus(FocusState.Programmatic);
            await Settle();
            Check(host.active == host.HomeTab && host.Tabs.ActualWidth == desktopTabs && MarkerAligned(),
                "Back restores the Home marker and moving focus keeps the row still");

            host.Avatar.Focus(FocusState.Keyboard);
            await Settle();
            Check(host.Avatar.FocusState == FocusState.Keyboard && host.Tabs.ActualWidth == desktopTabs,
                "Keyboard focus on the profile leaves the three navigation tabs still");
            await Invoke(host.Avatar);
            Check(host.Avatar.Flyout.IsOpen && host.Avatar.SettingsItem.ActualWidth > 0,
                "Opening the profile menu exposes Settings");
            DependencyObject? parent = host.Avatar.SettingsItem;
            while (parent != null && parent is not MenuFlyoutPresenter)
                parent = VisualTreeHelper.GetParent(parent);
            Check(parent is MenuFlyoutPresenter menu && menu.Background == (Brush)App.Current.Resources["GlassDense"] &&
                menu.SystemBackdrop == null && host.Avatar.SettingsItem.MinHeight >= 40 &&
                host.Avatar.SettingsItem.FontFamily.Source.StartsWith("SF Pro Text", StringComparison.Ordinal),
                "The profile menu uses a single dense glass layer and SF Pro commands");
            var settingsPeer = new MenuFlyoutItemAutomationPeer(host.Avatar.SettingsItem);
            ((IInvokeProvider)settingsPeer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Settle();
            var dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(host.XamlRoot)
                .Select(popup => FindSettings(popup.Child)).FirstOrDefault(candidate => candidate != null)
                ?? throw new InvalidOperationException("Opening Settings through the profile menu failed.");
            var picker = (ComboBox)dialog.FindName("NavigationPicker");
            var caption = (TitleBarLayout)Microsoft.UI.Xaml.Application.Current.Resources["TitleBarLayout"];
            var modal = caption.DialogSearch ?? throw new InvalidOperationException("Settings has no title-bar search.");
            Check(ReferenceEquals(modal.Page, dialog) && modal.Field.IsLoaded && modal.Field != search,
                "Settings hosts a separate search field inside the modal focus scope");
            modal.Field.SetTarget(modal.Page);
            var settingsQuery = (TextBox)modal.Field.FindName("Query");
            settingsQuery.Text = UiStrings.Current[LabelKey.ComposeNavSearch];
            await Settle();
            Check(dialog.SearchText == settingsQuery.Text && host.SearchText == "",
                "Typing in Settings leaves the browsing query untouched");
            settingsQuery.Text = "";
            await Settle();
            Check(picker.SelectedIndex == 0 && picker.Items.Count == 2, "Appearance exposes both layouts");
            picker.SelectedIndex = 1;
            string? target = null;
            host.WindowsFromSettings = host.UpdatesFromSettings = control =>
            {
                target = control;
                return Task.CompletedTask;
            };
            foreach (var (queryText, buttonName, expected) in new[]
                     {
                         ("tray", "WindowsOptions", "Tray"),
                         (UiStrings.Current[LabelKey.UpdatesChannelTitle], "UpdateOptions", "Channel")
                     })
            {
                dialog.Search(queryText);
                var button = (Button)dialog.FindName(buttonName);
                await Invoke(button);
                await Settle();
                Check(target == expected && ReferenceEquals(caption.DialogSearch?.Page, dialog) && dialog.SearchText == queryText &&
                    button.FocusState != FocusState.Unfocused && picker.SelectedIndex == 1 &&
                    model.Settings.Current.DesktopNavigation == DesktopNavigationLayout.TopBar,
                    $"Returning from {expected} restores search, link focus and unsaved profile changes");
            }
            dialog.Search("");
            await Invoke((Button)DialogPresentation.Part(dialog, "PrimaryButton")!);
            await host.DialogClosed.WaitAsync(TimeSpan.FromSeconds(5));
            await Settle();
            Check(caption.DialogSearch == null && search.IsLoaded, "Closing Settings releases the modal search field");
            Check(model.Settings.Current.DesktopNavigation == DesktopNavigationLayout.Sidebar,
                "Save applies the selected layout");
            Check(host.Navigation.ActualWidth == SidebarWidth && host.Tabs.Orientation == Orientation.Vertical &&
                host.Brand.Visibility == Visibility.Collapsed && MarkerAligned() &&
                host.SidebarSettings.Visibility == Visibility.Visible && host.Avatar.ActualWidth == 48,
                $"Sidebar preference takes effect in place ({host.Navigation.ActualWidth})");
            Check(host.TabSurface.Visibility == Visibility.Collapsed && host.SidebarSurface.Background == Brush("GlassQuiet") &&
                host.SidebarSurface.ActualWidth == 56 && host.SidebarSurface.ActualHeight == 224,
                "The sidebar replaces the top capsule with one glass surface for all four buttons");
            await Invoke(host.LibraryTab);
            Check(MarkerAligned() && host.SelectionMarker.ActualHeight > host.SelectionMarker.ActualWidth,
                "The sidebar marker follows Library on the vertical axis");
            host.Width = 296;
            await Settle();
            Check(host.Tabs.Orientation == Orientation.Horizontal && host.HomeTab.ActualWidth >= 40 &&
                host.Avatar.SettingsItem.Visibility == Visibility.Visible && host.HomeLabel.Visibility == Visibility.Collapsed &&
                host.Brand.Width == 28 && ClearOfCommands() && MarkerAligned(),
                "Compact windows keep the mark, three targets and fullscreen separate");
            host.Width = 1024;
            await Settle();
            Check(host.Navigation.ActualWidth == SidebarWidth && host.Tabs.Orientation == Orientation.Vertical && MarkerAligned(),
                "Returning to desktop width preserves the selected layout");
            host.Height = 208;
            await Settle();
            Check(host.Tabs.Orientation == Orientation.Horizontal && MarkerAligned() && ClearOfCommands(),
                "A short window falls back to the row without losing the current selection");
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

        bool MarkerAligned() => host.UsesSidebar
            ? Math.Abs(Center(host.SelectionMarker).Y - Center(host.active).Y) <= 1
            : Math.Abs(Center(host.SelectionMarker).X - Center(host.active).X) <= 1;

        bool ClearOfCommands()
        {
            var tabs = Bounds(host.Tabs);
            var brand = Bounds(host.Brand);
            var full = Bounds(host.Full);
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
