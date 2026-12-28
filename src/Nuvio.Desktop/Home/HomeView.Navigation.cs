using Microsoft.UI.Xaml;
using Nuvio.Desktop.Settings;
using global::Windows.System;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private Storyboard? selectionMotion, surfaceMotion;
    private double selectionTarget;
    private bool? frostedNavigation;
    private bool hoveringNavigation;
    private bool keyboardNavigation;

    private void LayoutNavigation()
    {
        var side = UsesSidebar;
        Navigation.HorizontalAlignment = side ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        Navigation.VerticalAlignment = side ? VerticalAlignment.Center : VerticalAlignment.Top;
        Navigation.Margin = side ? default : new Thickness(0, 10, 0, 0);
        Navigation.Padding = side ? new Thickness(14, 6, 14, 6) : new Thickness(4);
        Navigation.CornerRadius = new CornerRadius(side ? 0 : 32);
        Tabs.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
        Tabs.Spacing = side ? DesignMetrics.Size("SpaceL") : 0;
        SidebarSettings.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        var shortWindow = ActualHeight < 460;
        if (active == LibraryTab)
        {
            var gutter = ActualWidth switch { >= 1150 => 36, >= 760 => 26, _ => 16 };
            Library.Margin = new Thickness((side ? 68 : 0) + gutter, side || shortWindow ? 68 : 84, gutter, 0);
        }
        else Library.Margin = side ? new Thickness(95, shortWindow ? 12 : 52, 25, 0)
            : new Thickness(16, shortWindow ? 68 : 88, 16, 0);
        PageTitle.FontSize = DesignMetrics.Size(shortWindow ? "PageHeadingSize" : "CatalogHeadingSize");
        if (active != HomeTab)
            Full.Margin = new Thickness(0, 10, 12, 0);
        else if (Front.ActualWidth > 0)
            ResizeHome(Front.ActualWidth, Front.ActualHeight);

        var tint = (SolidColorBrush)Resources["NavigationSelection"];
        tint.Opacity = ProfileAppearance.Contrast.HighContrast ? 1 : .15;
        tint.Color = ((SolidColorBrush)Brush("Accent")).Color;
        SidebarSurface.Visibility = SidebarSelection.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        ResizeNavigation();
        MoveSelection(side);
        foreach (var item in new[] { HomeTab, SearchTab, LibraryTab })
        {
            var selected = ReferenceEquals(active, item);
            item.SetSelection(selected, item == HomeTab ? HomeLabel.Text : item == SearchTab ? SearchLabel.Text : LibraryLabel.Text);
            if (selected && !side) item.Background = tint;
            else item.ClearValue(BackgroundProperty);
            item.Foreground = selected ? Brush(side || ProfileAppearance.Contrast.HighContrast ? "SelectionForeground" : "PrimaryText") : Brush("SecondaryText");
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
        // Keep targets fixed as pointer and keyboard focus move across the row.
        var expand = !side && ActualWidth >= 640 && DesktopMotion.SystemSettings.TextScaleFactor <= 1.5;
        var size = side ? 24 : icon - 10;
        HomeIcon.Width = HomeIcon.Height = SearchIcon.Width = SearchIcon.Height =
            LibraryIcon.Width = LibraryIcon.Height = size;
        var target = DesignMetrics.Size("CommandHeight");
        HomeTab.Height = SearchTab.Height = LibraryTab.Height = side ? target : Math.Max(target, icon + 12);
        var labelWidth = ActualWidth >= 760 ? 104 : 68;
        var width = side ? target : icon + 20 + (expand ? labelWidth : 0);
        foreach (var button in new[] { HomeTab, SearchTab, LibraryTab }) button.Width = width;
        foreach (var label in new[] { HomeLabel, SearchLabel, LibraryLabel })
        {
            label.MaxWidth = labelWidth;
            label.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateNavigationSurface();
    }

    private void MoveTabFocus(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalSource is not Button current || current.Parent != Tabs) return;
        var step = (UsesSidebar, args.Key) switch
        {
            (true, VirtualKey.Up) or (false, VirtualKey.Left) => -1,
            (true, VirtualKey.Down) or (false, VirtualKey.Right) => 1,
            _ => 0
        };
        if (step == 0 || Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu)
            .HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down)) return;
        if (!UsesSidebar && FlowDirection == FlowDirection.RightToLeft) step *= -1;
        int count = UsesSidebar ? 4 : 3;
        int index = (Tabs.Children.IndexOf(current) + step + count) % count;
        args.Handled = ((Button)Tabs.Children[index]).Focus(FocusState.Keyboard);
    }

    private void UpdateNavigationSurface()
    {
        bool frosted = hoveringNavigation || keyboardNavigation ||
            (active == HomeTab && Feed.VerticalOffset > 35);
        bool? next = UsesSidebar ? null : frosted;
        var contrast = ProfileAppearance.Contrast.HighContrast;
        var background = UsesSidebar ? null : contrast ? Brush("Surface")
            : Brush(active == HomeTab ? "ArtworkCaption" : "ElevatedSurface");
        if (frostedNavigation == next && ReferenceEquals(Navigation.Background, background)) return;
        var animate = next.HasValue && frostedNavigation.HasValue && IsLoaded && DesktopMotion.Enabled;
        frostedNavigation = next;
        Navigation.Background = background;
        Frost.Visibility = contrast || UsesSidebar ? Visibility.Collapsed : Visibility.Visible;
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
        UpdateNavigationSurface();
    }

    private void LeaveNavigation(object sender, PointerRoutedEventArgs args)
    {
        hoveringNavigation = false;
        UpdateNavigationSurface();
    }

    private void NavigationFocus(object sender, RoutedEventArgs args)
    {
        keyboardNavigation = args.OriginalSource is Button { FocusState: FocusState.Keyboard };
        UpdateNavigationSurface();
    }

    private void NavigationBlur(object sender, RoutedEventArgs args)
    {
        keyboardNavigation = false;
        UpdateNavigationSurface();
    }
}
