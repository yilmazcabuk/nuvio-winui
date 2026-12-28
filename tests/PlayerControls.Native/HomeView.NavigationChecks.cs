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
        window.Content = new Grid { Children = { host } };
        window.Activate();
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Settle();
            Check(host.Navigation.ActualWidth == 200 && host.Navigation.ActualHeight == 48 &&
                host.Navigation.HorizontalAlignment == HorizontalAlignment.Center && host.HomeTab.ActualWidth == 48 &&
                host.Navigation.Margin.Top == 10 && host.AvatarIcon.ActualWidth == 28,
                $"Centered desktop capsule ({host.Navigation.ActualWidth} × {host.Navigation.ActualHeight})");
            Check(host.HomeTab.Background is SolidColorBrush { Opacity: < .16 and > .14 } &&
                host.SidebarSettings.Visibility == Visibility.Collapsed && host.TopSettings.Visibility == Visibility.Visible,
                "Translucent active tab with Settings in the profile menu");
            Check(new ButtonAutomationPeer(host.Avatar).GetName() == model.ProfileMenuLabel &&
                model.ProfileMenuLabel.Contains(host.ProfileLabel.Text, StringComparison.Ordinal) &&
                new ButtonAutomationPeer(host.SearchTab).GetName() == UiStrings.Current[LabelKey.ComposeNavSearch],
                "Localized accessible names");
            Check(!host.CanGoBack, "Home has no back destination");
            await Invoke(host.SearchTab);
            Check(host.CanGoBack && host.active == host.SearchTab && host.Query.Visibility == Visibility.Visible &&
                host.Navigation.ActualWidth == 616 && host.Avatar.ActualWidth == 152 &&
                host.Library.Margin.Top >= host.Navigation.Margin.Top + host.Navigation.ActualHeight,
                $"Search expands the bar above its controls ({host.Navigation.ActualWidth})");
            await Invoke(host.LibraryTab);
            Check(host.active == host.LibraryTab && host.Open.Visibility == Visibility.Visible,
                "Library actions remain accessible");
            host.GoBack();
            Check(!host.CanGoBack && host.active == host.HomeTab, "Back from Library returns to Home");
            host.Full.Focus(FocusState.Programmatic);
            await Settle();
            Check(host.active == host.HomeTab && host.Navigation.ActualWidth == 200, "Moving focus off the Home navigation restores the compact capsule");

            host.Avatar.Focus(FocusState.Keyboard);
            await Settle();
            Check(host.ProfileLabel.Visibility == Visibility.Visible && host.Navigation.ActualWidth == 616,
                "Keyboard focus reveals the profile action");
            await Invoke(host.Avatar);
            Check(host.ProfileMenu.IsOpen && host.TopSettings.ActualWidth > 0,
                "Opening the profile menu exposes Settings");
            var settingsPeer = new MenuFlyoutItemAutomationPeer(host.TopSettings);
            ((IInvokeProvider)settingsPeer.GetPattern(PatternInterface.Invoke)).Invoke();
            await Settle();
            var dialog = VisualTreeHelper.GetOpenPopupsForXamlRoot(host.XamlRoot)
                .Select(popup => FindSettings(popup.Child)).FirstOrDefault(candidate => candidate != null)
                ?? throw new InvalidOperationException("Opening Settings through the profile menu failed.");
            var picker = (ComboBox)dialog.FindName("NavigationPicker");
            Check(picker.SelectedIndex == 0 && picker.Items.Count == 2, "Appearance exposes both layouts");
            picker.SelectedIndex = 1;
            dialog.Hide();
            await host.DialogClosed.WaitAsync(TimeSpan.FromSeconds(5));
            await Settle();
            Check(model.Settings.Current.DesktopNavigation == DesktopNavigationLayout.Sidebar,
                "Closing Settings saves the selected layout");
            Check(host.Navigation.ActualWidth == 68 && host.Tabs.Orientation == Orientation.Vertical &&
                host.SidebarSettings.Visibility == Visibility.Visible && host.TopSettings.Visibility == Visibility.Collapsed,
                $"Sidebar preference takes effect in place ({host.Navigation.ActualWidth})");
            host.Width = 480;
            await Settle();
            Check(host.Navigation.ActualWidth == 192 && host.Tabs.Orientation == Orientation.Horizontal &&
                host.TopSettings.Visibility == Visibility.Visible && host.HomeLabel.Visibility == Visibility.Collapsed,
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
