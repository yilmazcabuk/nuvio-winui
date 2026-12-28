using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private Storyboard? navigationMotion;
    private double navigationTarget;
    private bool? frostedNavigation;
    private bool hoveringNavigation;
    private bool keyboardNavigation;
    private bool profileMenuOpen;

    private void LayoutNavigation()
    {
        var side = UsesSidebar;
        Navigation.HorizontalAlignment = side ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Navigation.VerticalAlignment = side ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        Navigation.Margin = side ? default : new Thickness(0, 10, 0, 0);
        Navigation.Padding = side ? new Thickness(15, 0, 15, 0) : new Thickness(4);
        Navigation.CornerRadius = new CornerRadius(side ? 0 : 32);
        Tabs.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
        Tabs.Spacing = side ? 18 : 0;
        SidebarSettings.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        TopSettings.Visibility = side ? Visibility.Collapsed : Visibility.Visible;
        ProfileMenu.Placement = side ? FlyoutPlacementMode.Right : FlyoutPlacementMode.Bottom;
        Grid.SetColumn(Avatar, side ? 0 : 1);
        Avatar.VerticalAlignment = side ? VerticalAlignment.Top : VerticalAlignment.Center;
        Avatar.Margin = side ? new Thickness(0, 31, 0, 0) : default;
        Library.Margin = side ? new Thickness(95, 52, 25, 0) : new Thickness(24, 88, 24, 0);

        var tint = (SolidColorBrush)Resources["NavigationSelection"];
        tint.Color = ((SolidColorBrush)Brush("Accent")).Color;
        foreach (var item in new[] { HomeTab, SearchTab, LibraryTab })
        {
            var selected = ReferenceEquals(active, item);
            if (selected) item.Background = side ? Brush("Selection") : tint;
            else item.ClearValue(BackgroundProperty);
            item.Foreground = selected ? Brush(side ? "SelectionForeground" : "PrimaryText") : Brush("SecondaryText");
            item.CornerRadius = new CornerRadius(side ? 14 : 24);
        }
        ResizeNavigation();
    }

    private void ResizeNavigation()
    {
        var side = UsesSidebar;
        var icon = ActualWidth switch { < 800 => 26, > 1600 => 30, _ => 28 };
        // Leave the fullscreen control clear of the expanding capsule.
        var expand = !side && ActualWidth >= 640 &&
            (hoveringNavigation || keyboardNavigation || profileMenuOpen || active != HomeTab);
        var size = side ? 24 : icon - 10;
        HomeIcon.Width = HomeIcon.Height = SearchIcon.Width = SearchIcon.Height =
            LibraryIcon.Width = LibraryIcon.Height = size;
        AvatarIcon.Width = AvatarIcon.Height = side ? 32 : icon;
        Avatar.Height = HomeTab.Height = SearchTab.Height = LibraryTab.Height = side ? 38 : icon + 12;
        var width = side ? 38 : icon + 20 + (expand ? 64 : 0);
        if (navigationTarget != width) SetTabWidth(width, expand);
        UpdateNavigationSurface();
    }

    private void SetTabWidth(double width, bool expand)
    {
        // Only animate the 64px label reveal. Resizes and sidebar transitions settle immediately.
        var animate = Math.Abs(width - navigationTarget) == 64 && IsLoaded && preferences.AnimationsEnabled;
        navigationTarget = width;
        var from = HomeTab.ActualWidth;
        navigationMotion?.Stop();
        navigationMotion = null;
        var buttons = new[] { HomeTab, SearchTab, LibraryTab, Avatar };
        var labels = new[] { HomeLabel, SearchLabel, LibraryLabel, SettingsLabel };
        foreach (var button in buttons) button.Width = width;
        foreach (var label in labels) label.Visibility = expand || animate ? Visibility.Visible : Visibility.Collapsed;
        if (!animate) return;

        var transition = navigationMotion = new Storyboard();
        foreach (var button in buttons) Add(button, "Width", from, width);
        foreach (var label in labels)
        {
            Add(label, "MaxWidth", expand ? 0 : 64, expand ? 64 : 0);
            Add(label, "Opacity", expand ? 0 : 1, expand ? 1 : 0);
        }
        transition.Completed += (_, _) =>
        {
            if (navigationMotion != transition) return;
            if (!expand) foreach (var label in labels) label.Visibility = Visibility.Collapsed;
            transition.Stop();
            navigationMotion = null;
        };
        transition.Begin();

        void Add(FrameworkElement target, string property, double start, double end)
        {
            var animation = new DoubleAnimation
            {
                From = start, To = end, Duration = TimeSpan.FromMilliseconds(320),
                EnableDependentAnimation = property != "Opacity",
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            transition.Children.Add(animation);
        }
    }

    private void UpdateNavigationSurface()
    {
        bool frosted = hoveringNavigation || keyboardNavigation || profileMenuOpen ||
            (active == HomeTab && Feed.VerticalOffset > 35);
        bool? next = UsesSidebar ? null : frosted;
        if (frostedNavigation == next) return;
        frostedNavigation = next;
        Navigation.Background = next == null ? null : (Brush)Resources[frosted ? "NavigationFrost" : "NavigationSurface"];
    }

    private void EnterNavigation(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse) return;
        hoveringNavigation = true;
        ResizeNavigation();
    }

    private void LeaveNavigation(object sender, PointerRoutedEventArgs args)
    {
        hoveringNavigation = false;
        ResizeNavigation();
    }

    private void NavigationFocus(object sender, RoutedEventArgs args)
    {
        keyboardNavigation = args.OriginalSource is Button { FocusState: FocusState.Keyboard };
        ResizeNavigation();
    }

    private void NavigationBlur(object sender, RoutedEventArgs args)
    {
        keyboardNavigation = false;
        ResizeNavigation();
    }

    private void ProfileMenuOpened(object sender, object args)
    {
        profileMenuOpen = true;
        ResizeNavigation();
    }

    private void ProfileMenuClosed(object sender, object args)
    {
        profileMenuOpen = false;
        ResizeNavigation();
    }
}
