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
            Check(host.Navigation.ActualWidth == 464 && host.Navigation.ActualHeight == 48 &&
                host.Navigation.HorizontalAlignment == HorizontalAlignment.Center && host.HomeTab.ActualWidth == 152 && host.HomeLabel.Visibility == Visibility.Visible &&
                host.Navigation.Margin.Top == 10 && host.Avatar.ActualWidth == 48,
                $"Centered desktop capsule ({host.Navigation.ActualWidth} × {host.Navigation.ActualHeight})");
            Check(host.HomeTab.Background is SolidColorBrush { Opacity: < .16 and > .14 } &&
                host.SidebarSettings.Visibility == Visibility.Collapsed && host.Avatar.SettingsItem.Visibility == Visibility.Visible,
                "Translucent active tab with Settings in the profile menu");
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
                host.Navigation.ActualWidth == 464 && host.Avatar.ActualWidth == 48 &&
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
            Check(host.active == host.LibraryTab && host.LibraryTools.Visibility == Visibility.Visible &&
                query.PlaceholderText == UiStrings.Current[LabelKey.WindowsSearchLibrary] &&
                host.LibraryEmpty.Visibility == Visibility.Visible && host.BrowseTitles.Visibility == Visibility.Visible,
                "An empty Library keeps actions and a way to find titles accessible");
            host.GoBack();
            Check(!host.CanGoBack && host.active == host.HomeTab, "Back from Library returns to Home");
            host.Full.Focus(FocusState.Programmatic);
            await Settle();
            Check(host.active == host.HomeTab && host.Navigation.ActualWidth == 464, "Moving focus off the Home navigation keeps the capsule still");

            host.Avatar.Focus(FocusState.Keyboard);
            await Settle();
            Check(host.Avatar.FocusState == FocusState.Keyboard && host.Navigation.ActualWidth == 464,
                "Keyboard focus on the profile leaves the three navigation tabs still");
            await Invoke(host.Avatar);
            Check(host.Avatar.Flyout.IsOpen && host.Avatar.SettingsItem.ActualWidth > 0,
                "Opening the profile menu exposes Settings");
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
            Check(host.Navigation.ActualWidth == 68 && host.Tabs.Orientation == Orientation.Vertical &&
                host.SidebarSettings.Visibility == Visibility.Visible && host.Avatar.ActualWidth == 48,
                $"Sidebar preference takes effect in place ({host.Navigation.ActualWidth})");
            host.Width = 480;
            await Settle();
            Check(host.Navigation.ActualWidth == 146 && host.Tabs.Orientation == Orientation.Horizontal &&
                host.Avatar.SettingsItem.Visibility == Visibility.Visible && host.HomeLabel.Visibility == Visibility.Collapsed,
                "Compact windows restore the top bar");
            host.Width = 1024;
            await Settle();
            Check(host.Navigation.ActualWidth == 68 && host.Tabs.Orientation == Orientation.Vertical,
                "Returning to desktop width preserves the selected layout");
        }
        finally
        {
            model.Cancel();
            window.Content = null;
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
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
