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
    private Storyboard? selectionMotion, surfaceMotion;
    private double selectionTarget;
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
        var shortWindow = ActualHeight < 460;
        Library.Margin = side ? new Thickness(95, shortWindow ? 12 : 52, 25, 0)
            : new Thickness(16, shortWindow ? 68 : 88, 16, 0);
        PageTitle.Visibility = shortWindow && active == SearchTab ? Visibility.Collapsed : Visibility.Visible;
        if (active != HomeTab)
            Full.Margin = new Thickness(0, 10, 12, 0);
        else if (Front.ActualWidth > 0)
            ResizeHome(Front.ActualWidth, Front.ActualHeight);

        var tint = (SolidColorBrush)Resources["NavigationSelection"];
        tint.Color = ((SolidColorBrush)Brush("Accent")).Color;
        SidebarSelection.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        ResizeNavigation();
        MoveSelection(side);
        foreach (var item in new[] { HomeTab, SearchTab, LibraryTab })
        {
            var selected = ReferenceEquals(active, item);
            if (selected && !side) item.Background = tint;
            else item.ClearValue(BackgroundProperty);
            item.Foreground = selected ? Brush(side ? "SelectionForeground" : "PrimaryText") : Brush("SecondaryText");
            item.CornerRadius = new CornerRadius(side ? 14 : 24);
        }
    }

    private void MoveSelection(bool side)
    {
        // The sidebar stack is centered as a unit, including its fourth (settings) button.
        var step = HomeTab.Height + Tabs.Spacing;
        var target = side ? (Tabs.Children.IndexOf(active) - (Tabs.Children.Count - 1) / 2d) * step : 0;
        if (target == selectionTarget) return;
        var start = SelectionOffset.Y;
        selectionMotion?.Stop();
        selectionTarget = SelectionOffset.Y = target;
        if (!side || start == 0 || !DesktopMotion.Enabled) return;
        selectionMotion = new Storyboard { FillBehavior = FillBehavior.Stop };
        DesktopMotion.Tween(selectionMotion, SelectionOffset, "Y", start, target, DesktopMotion.Fast);
        selectionMotion.Begin();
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
        var labelWidth = ActualWidth >= 760 ? 104 : 68;
        var width = side ? 38 : icon + 20 + (expand ? labelWidth : 0);
        if (navigationTarget != width) SetTabWidth(width, expand, labelWidth);
        UpdateNavigationSurface();
    }

    private void SetTabWidth(double width, bool expand, double labelWidth)
    {
        // Only animate a label reveal. Resizes and sidebar transitions settle immediately.
        var animate = Math.Abs(width - navigationTarget) == labelWidth && IsLoaded && DesktopMotion.Enabled;
        var fraction = Math.Clamp((HomeTab.ActualWidth - Math.Min(navigationTarget, width)) / labelWidth, 0, 1);
        navigationTarget = width;
        var from = HomeTab.ActualWidth;
        navigationMotion?.Stop();
        navigationMotion = null;
        var buttons = new[] { HomeTab, SearchTab, LibraryTab, Avatar };
        var labels = new[] { HomeLabel, SearchLabel, LibraryLabel, ProfileLabel };
        foreach (var button in buttons) button.Width = width;
        foreach (var label in labels)
        {
            label.MaxWidth = labelWidth;
            label.Visibility = expand || animate ? Visibility.Visible : Visibility.Collapsed;
        }
        if (!animate) return;

        var transition = navigationMotion = new Storyboard();
        foreach (var button in buttons) Add(button, "Width", from, width);
        foreach (var label in labels)
        {
            Add(label, "MaxWidth", labelWidth * fraction, expand ? labelWidth : 0);
            Add(label, "Opacity", fraction, expand ? 1 : 0);
        }
        transition.Completed += (_, _) =>
        {
            if (navigationMotion != transition) return;
            if (!expand) foreach (var label in labels) label.Visibility = Visibility.Collapsed;
            transition.Stop();
            navigationMotion = null;
        };
        transition.Begin();

        void Add(FrameworkElement target, string property, double start, double end) =>
            DesktopMotion.Tween(transition, target, property, start, end, 320,
                dependent: property != "Opacity", spline: DesktopMotion.FastOutSlowIn());
    }

    private void UpdateNavigationSurface()
    {
        bool frosted = hoveringNavigation || keyboardNavigation || profileMenuOpen ||
            (active == HomeTab && Feed.VerticalOffset > 35);
        bool? next = UsesSidebar ? null : frosted;
        if (frostedNavigation == next) return;
        var animate = next.HasValue && frostedNavigation.HasValue && IsLoaded && DesktopMotion.Enabled;
        frostedNavigation = next;
        Navigation.Background = next == null ? null : (Brush)Resources["NavigationSurface"];
        var from = Frost.Opacity;
        surfaceMotion?.Stop();
        Frost.Opacity = next == true ? 1 : 0;
        if (!animate) return;
        surfaceMotion = new Storyboard { FillBehavior = FillBehavior.Stop };
        DesktopMotion.Tween(surfaceMotion, Frost, "Opacity", from, Frost.Opacity, 320, spline: DesktopMotion.FastOutSlowIn());
        surfaceMotion.Begin();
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
