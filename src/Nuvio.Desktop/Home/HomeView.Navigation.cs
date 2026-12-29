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
    private const double SidebarWidth = 68, SidebarHeight = 224, HeaderHeight = 60;
    private Storyboard? selectionMotion;
    private (bool Sidebar, double Step, int Index)? markerPosition;
    internal readonly record struct SearchSlot(double X, double Width, double CenterY, double ProfileInset);
    internal SearchSlot? HeaderSearch { get; private set; }
    public event Action? SearchContextChanged;

    private void LayoutNavigation()
    {
        var side = UsesSidebar;
        var gutter = DesignMetrics.PageGutter(ActualWidth);
        Navigation.HorizontalAlignment = side ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        Navigation.VerticalAlignment = side ? VerticalAlignment.Center : VerticalAlignment.Top;
        Navigation.Width = side ? SidebarWidth : double.NaN;
        Navigation.Height = side ? SidebarHeight : HeaderHeight;
        Tabs.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
        NavigationSurface.CornerRadius = new(side ? 22 : 18);
        SidebarDivider.Visibility = SidebarSettings.Visibility = side ? Visibility.Visible : Visibility.Collapsed;

        // Use a separate row in the rail so rounded border pixels never push Settings over fullscreen.
        TabTrack.VerticalAlignment = side ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        Grid.SetRow(Full, side ? 1 : 0);
        Full.HorizontalAlignment = side ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        Full.VerticalAlignment = VerticalAlignment.Center;
        Full.Width = side ? SidebarSettings.Width : Full.Height;
        Full.CornerRadius = new(side ? 14 : Full.Height / 2);
        Full.BorderThickness = new(side ? 0 : 1);
        if (side) Full.ClearValue(BackgroundProperty);
        else Full.Background = Brush("CinematicSurface");

        var contrast = ProfileAppearance.Contrast.HighContrast;
        SelectionMarker.Background = Brush(contrast ? "Selection" : "CinematicTint");
        SelectionMarker.BorderBrush = Brush(contrast ? "Selection" : "CinematicEdge");
        HeaderShade.Visibility = !side && active == HomeTab && !contrast
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateNavigationSurface();
        ResizeNavigation(side, gutter);
        MoveSelection(side);
        StyleDestination(HomeTab, HomeLabel, HomeGlyph);
        StyleDestination(SearchTab, SearchLabel, DiscoverGlyph, CompassNeedle);
        StyleDestination(LibraryTab, LibraryLabel, LibraryGlyph, LibraryHandle);

        var shortWindow = ActualHeight < 460;
        if (active == LibraryTab)
        {
            var inset = ActualWidth switch { >= 1150 => 36, >= 760 => 26, _ => 16 };
            Library.Margin = new Thickness((side ? SidebarWidth : 0) + inset, side || shortWindow ? 68 : 84, inset, 0);
        }
        else Library.Margin = side ? new Thickness(SidebarWidth + 27, shortWindow ? 12 : 52, 25, 0)
            : new Thickness(16, shortWindow ? 68 : 88, 16, 0);
        PageTitle.FontSize = DesignMetrics.Size(shortWindow ? "PageHeadingSize" : "CatalogHeadingSize");
        if (active == HomeTab && Front.ActualWidth > 0)
            ResizeHome(Front.ActualWidth, Front.ActualHeight);
    }

    private void StyleDestination(ChoiceButton button, TextBlock label, NavPath glyph, NavPath? detail = null)
    {
        var selected = button == active;
        var highlight = selected && ProfileAppearance.Contrast.HighContrast;
        button.SetSelection(selected, label.Text);
        button.Foreground = Brush(highlight ? "SelectionForeground" : selected ? "PrimaryText" : "SecondaryText");
        glyph.Stroke = selected && !highlight ? Brush("CinematicAccent") : button.Foreground;
        glyph.Fill = selected ? glyph.Stroke : null;
        if (detail != null)
            detail.Stroke = selected ? Brush(highlight ? "Selection" : "CinematicInk") : glyph.Stroke;
    }

    private void ResizeNavigation(bool side, double gutter)
    {
        // The bundled wordmark starts with the play symbol. Keep just the symbol at compact widths.
        Brand.Width = ActualWidth >= 680 && !ProfileAppearance.Contrast.HighContrast ? 88 : 28;
        BrandClip.Rect = new global::Windows.Foundation.Rect(0, 0, Brand.Width, Brand.Height);
        Brand.Margin = new Thickness(gutter, 0, 0, 0);
        Brand.Visibility = side || ActualWidth < 248 ? Visibility.Collapsed : Visibility.Visible;

        // The narrow layout reserves equal end space so the tabs center under search.
        var edge = gutter + Math.Max(Full.Width, Brand.Width) + 8;
        var room = Math.Floor((ActualWidth - 2 * edge - 8) / 3);
        var labels = !side && room >= 94;
        var width = side ? SidebarSettings.Width : Math.Clamp(room, 40, 76);
        HomeTab.Height = SearchTab.Height = LibraryTab.Height = side ? 44 : DesignMetrics.Size("CommandHeight");
        if (labels)
        {
            // Measure the localized rows, including the icon and the current Windows text scale.
            SizeIcons(18);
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
            if (labels) width = Math.Max(Math.Ceiling(required), Math.Min(room, 116));
        }
        if (!labels)
        {
            SizeIcons(22);
            HomeLabel.Visibility = SearchLabel.Visibility = LibraryLabel.Visibility = Visibility.Collapsed;
        }
        HomeTab.Width = SearchTab.Width = LibraryTab.Width = width;
        NavigationSurface.Width = (side ? width : 3 * width) + 8;
        NavigationSurface.Height = side ? SidebarHeight : HomeTab.Height + 8;

        // The shell owns one editor across pages. Give it a slot beside the measured
        // tabs on desktop, keeping the same text, keyboard focus and native Clear button.
        var tabsLeft = gutter + Brand.Width + Math.Clamp(ActualWidth * .045, 28, 64);
        var fieldEnd = ActualWidth - gutter - Avatar.Width - 8 - Full.Width - 16;
        var available = fieldEnd - tabsLeft - NavigationSurface.Width - 32;
        var inline = !side && ActualWidth >= 960 && available >= 280 && ReleaseBanner.Visibility == Visibility.Collapsed &&
            TitleBarLayout.SearchHeight(DesktopMotion.SystemSettings.TextScaleFactor) <= HeaderHeight - 8;
        TabTrack.HorizontalAlignment = NavigationSurface.HorizontalAlignment =
            inline ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        NavigationSurface.Margin = inline ? new Thickness(tabsLeft, 0, 0, 0) : default;
        TabTrack.Margin = inline ? new Thickness(tabsLeft + 4, 0, 0, 0) : default;
        Full.Margin = side ? new Thickness(0, 0, 0, 4) :
            new Thickness(0, 0, gutter + (inline ? Avatar.Width + 8 : 0), 0);
        var fieldWidth = Math.Min(available, Math.Min(ActualWidth * .31, 380));
        SearchSlot? slot = inline ? new(fieldEnd - fieldWidth, fieldWidth, HeaderHeight / 2, gutter) : null;
        if (HeaderSearch != slot)
        {
            HeaderSearch = slot;
            SearchContextChanged?.Invoke();
        }

        void SizeIcons(double size)
        {
            HomeIcon.Width = HomeIcon.Height = DiscoverIcon.Width = DiscoverIcon.Height =
                LibraryIcon.Width = LibraryIcon.Height = size;
        }
    }

    private void MoveSelection(bool side)
    {
        SelectionMarker.Width = HomeTab.Width;
        SelectionMarker.Height = HomeTab.Height;
        var step = side ? HomeTab.Height : HomeTab.Width;
        var index = Tabs.Children.IndexOf(active);
        if (markerPosition == (side, step, index)) return;
        var animate = markerPosition is { } previous && previous.Sidebar == side && previous.Step == step &&
            IsLoaded && DesktopMotion.Enabled && !ProfileAppearance.Contrast.HighContrast;
        markerPosition = (side, step, index);
        var start = side ? SelectionOffset.Y : SelectionOffset.X;
        selectionMotion?.Stop();
        selectionMotion = null;

        // Start at the leading tab. XAML mirrors horizontal translation in RTL.
        var target = index * step;
        SelectionOffset.X = side ? 0 : target;
        SelectionOffset.Y = side ? target : 0;
        if (!animate) return;
        selectionMotion = new Storyboard { FillBehavior = FillBehavior.Stop };
        DesktopMotion.Tween(selectionMotion, SelectionOffset, side ? "Y" : "X", start, target, DesktopMotion.Normal);
        selectionMotion.Begin();
    }

    private void MoveTabFocus(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalSource is not Button current) return;
        var step = (UsesSidebar, args.Key) switch
        {
            (true, VirtualKey.Up) or (false, VirtualKey.Left) => -1,
            (true, VirtualKey.Down) or (false, VirtualKey.Right) => 1,
            _ => 0
        };
        if (step == 0 || Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu)
            .HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down)) return;
        if (!UsesSidebar && FlowDirection == FlowDirection.RightToLeft) step *= -1;
        Button[] items = UsesSidebar
            ? [HomeTab, SearchTab, LibraryTab, SidebarSettings, Full]
            : [HomeTab, SearchTab, LibraryTab];
        var index = Array.IndexOf(items, current);
        if (index >= 0)
            args.Handled = items[(index + step + items.Length) % items.Length].Focus(FocusState.Keyboard);
    }

    private void UpdateNavigationSurface()
    {
        // Let the artwork fade out under both rows as the feed passes behind the header.
        var opacity = HeaderShade.Visibility == Visibility.Visible ? Math.Clamp(Feed.VerticalOffset / HeaderHeight, 0, 1) : 1;
        HeaderSurface.Opacity = UsesSidebar ? 0 : opacity;
        HeaderShade.Opacity = 1 - opacity;
    }
}
