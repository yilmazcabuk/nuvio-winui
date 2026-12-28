using Microsoft.UI.Xaml;
using Nuvio.Desktop.Settings;
using global::Windows.System;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using NavPath = Microsoft.UI.Xaml.Shapes.Path;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private const double SidebarWidth = 68, SidebarHeight = 224, HeaderHeight = 60, CapsuleInset = 6;
    private Storyboard? selectionMotion;
    private (bool Sidebar, double Step, int Index)? markerPosition;

    private void LayoutNavigation()
    {
        var side = UsesSidebar;
        var gutter = DesignMetrics.PageGutter(ActualWidth);
        Navigation.HorizontalAlignment = side ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        Navigation.VerticalAlignment = side ? VerticalAlignment.Center : VerticalAlignment.Top;
        Navigation.Width = side ? SidebarWidth : double.NaN;
        Navigation.Height = side ? SidebarHeight : HeaderHeight;
        Navigation.Margin = side ? new Thickness(10, 0, 0, 0) : default;
        Tabs.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
        Tabs.Spacing = side ? DesignMetrics.Size("SpaceL") : 0;
        SidebarSurface.Visibility = SidebarSettings.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        TabSurface.Visibility = side ? Visibility.Collapsed : Visibility.Visible;
        Full.Margin = new Thickness(0, (HeaderHeight - Full.Height) / 2, gutter, 0);
        HeaderShade.Visibility = !side && active == HomeTab && !ProfileAppearance.Contrast.HighContrast
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateNavigationSurface();
        ResizeNavigation(side, gutter);
        MoveSelection(side);
        StyleDestination(HomeTab, HomeLabel, HomeGlyph);
        StyleDestination(SearchTab, SearchLabel, DiscoverGlyph);
        StyleDestination(LibraryTab, LibraryLabel, LibraryGlyph);

        var shortWindow = ActualHeight < 460;
        var inlineFullscreen = active == LibraryTab && side && ActualWidth >= 1050;
        LibraryTools.ReserveFullscreen(inlineFullscreen);
        if (active == LibraryTab)
        {
            var inset = ActualWidth switch { >= 1150 => 36, >= 760 => 26, _ => 16 };
            var top = inlineFullscreen ? shortWindow ? 12 : 44 : side || shortWindow ? 68 : 84;
            Library.Margin = new Thickness((side ? SidebarWidth : 0) + inset, top, inset, 0);
            if (inlineFullscreen) Full.Margin = new Thickness(0, top + 3, inset, 0);
        }
        else Library.Margin = side ? new Thickness(SidebarWidth + 27, shortWindow ? 12 : 52, 25, 0)
            : new Thickness(16, shortWindow ? 68 : 88, 16, 0);
        PageTitle.FontSize = DesignMetrics.Size(shortWindow ? "PageHeadingSize" : "CatalogHeadingSize");
        if (active == HomeTab && Front.ActualWidth > 0)
            ResizeHome(Front.ActualWidth, Front.ActualHeight);
    }

    private void StyleDestination(ChoiceButton button, TextBlock label, NavPath glyph)
    {
        var selected = button == active;
        var highlight = selected && ProfileAppearance.Contrast.HighContrast;
        button.SetSelection(selected, label.Text);
        button.Foreground = Brush(highlight ? "SelectionForeground" : "PrimaryText");
        if (selected && UsesSidebar) button.Background = Brush(highlight ? "Selection" : "GlassSelection");
        else button.ClearValue(BackgroundProperty);
        glyph.Fill = selected ? button.Foreground : null;
    }

    private void ResizeNavigation(bool side, double gutter)
    {
        // The bundled wordmark starts with the play symbol. Keep just the symbol at compact widths.
        Brand.Width = ActualWidth >= 680 && !ProfileAppearance.Contrast.HighContrast ? 88 : 28;
        BrandClip.Rect = new global::Windows.Foundation.Rect(0, 0, Brand.Width, Brand.Height);
        Brand.Margin = new Thickness(gutter, 0, 0, 0);
        Brand.Visibility = side || ActualWidth < 248 ? Visibility.Collapsed : Visibility.Visible;

        // Reserve equal space on both ends so the tabs stay centered on the title-bar search.
        var edge = gutter + Math.Max(Full.Width, Brand.Width) + CapsuleInset + 8;
        var room = Math.Floor((ActualWidth - 2 * edge) / 3);
        var labels = !side && room >= 100;
        var width = side ? SidebarSettings.Width : Math.Clamp(room, 40, 64);
        if (labels)
        {
            // Measure the localized rows, including the icon and the current Windows text scale.
            HomeLabel.Visibility = SearchLabel.Visibility = LibraryLabel.Visibility = Visibility.Visible;
            var required = 0d;
            foreach (var tab in new[] { HomeTab, SearchTab, LibraryTab })
            {
                var row = (StackPanel)tab.Content;
                row.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                required = Math.Max(required, row.DesiredSize.Width + 24);
                if (row.DesiredSize.Height > tab.Height - 4) labels = false;
            }
            labels &= required <= room;
            if (labels) width = Math.Max(Math.Ceiling(required), Math.Min(room, 132));
        }
        if (!labels) HomeLabel.Visibility = SearchLabel.Visibility = LibraryLabel.Visibility = Visibility.Collapsed;
        HomeTab.Width = SearchTab.Width = LibraryTab.Width = width;
        TabSurface.Width = 3 * width + 2 * CapsuleInset;
        TabSurface.Height = HomeTab.Height + 2 * CapsuleInset;
    }

    private void MoveSelection(bool side)
    {
        var step = (side ? HomeTab.Height : HomeTab.Width) + Tabs.Spacing;
        var index = Tabs.Children.IndexOf(active);
        var contrast = ProfileAppearance.Contrast.HighContrast;
        SelectionMarker.Background = Brush(side || contrast ? "Selection" : "GlassSelection");
        if (markerPosition == (side, step, index)) return;
        var animate = markerPosition is { } previous && previous.Sidebar == side && previous.Step == step &&
            IsLoaded && DesktopMotion.Enabled && !contrast;
        markerPosition = (side, step, index);
        var start = side ? SelectionOffset.Y : SelectionOffset.X;
        selectionMotion?.Stop();
        selectionMotion = null;

        SelectionMarker.HorizontalAlignment = side ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        SelectionMarker.Margin = side ? new Thickness(8, 0, 0, 0) : default;
        SelectionMarker.CornerRadius = new CornerRadius(side ? 2 : HomeTab.Height / 2);
        SelectionMarker.Width = side ? 3 : HomeTab.Width;
        SelectionMarker.Height = side ? 22 : HomeTab.Height;
        // The vertical stack includes Settings. XAML mirrors the horizontal transform for RTL.
        var target = (index - (side ? 1.5 : 1)) * step;
        SelectionOffset.X = side ? 0 : target;
        SelectionOffset.Y = side ? target : 0;
        if (!animate) return;
        selectionMotion = new Storyboard { FillBehavior = FillBehavior.Stop };
        DesktopMotion.Tween(selectionMotion, SelectionOffset, side ? "Y" : "X", start, target, DesktopMotion.Fast);
        selectionMotion.Begin();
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
        // Let the artwork fade out under both rows as the feed passes behind the header.
        var opacity = HeaderShade.Visibility == Visibility.Visible ? Math.Clamp(Feed.VerticalOffset / HeaderHeight, 0, 1) : 1;
        HeaderSurface.Opacity = UsesSidebar ? 0 : opacity;
        HeaderShade.Opacity = 1 - opacity;
    }
}
