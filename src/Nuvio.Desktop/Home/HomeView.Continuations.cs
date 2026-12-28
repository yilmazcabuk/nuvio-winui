using System.Numerics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private void ConfigureContinuationRow(Grid shelf, GridView row, Button previous, Button next)
    {
        // The item presenter includes the gutter. Give feedback on the rounded card alone.
        var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        row.Resources.ThemeDictionaries["Dark"] = new ResourceDictionary
        {
            ["GridViewItemBackgroundPointerOver"] = clear,
            ["GridViewItemBackgroundPressed"] = clear,
            ["GridViewItemForegroundPointerOver"] = Microsoft.UI.Xaml.Application.Current.Resources["PrimaryText"]
        };

        // Only observe the virtualized viewport while the mouse is over this shelf.
        ScrollViewer? viewport = null;
        long widthToken = 0;
        shelf.PointerEntered += (_, args) =>
        {
            if (args.Pointer.PointerDeviceType == PointerDeviceType.Touch || viewport != null) return;
            viewport = RowViewport(row);
            if (viewport == null) return;
            viewport.ViewChanged += Scrolled;
            widthToken = viewport.RegisterPropertyChangedCallback(ScrollViewer.ScrollableWidthProperty, (_, _) => Refresh());
            Refresh();
        };
        shelf.PointerExited += (_, _) => Leave();
        shelf.Unloaded += (_, _) => Leave();
        previous.Click += (_, _) => Page(-1);
        next.Click += (_, _) => Page(1);

        void Scrolled(object? sender, ScrollViewerViewChangedEventArgs args) => Refresh();

        void Refresh()
        {
            previous.Visibility = viewport is { HorizontalOffset: > .5 } ? Visibility.Visible : Visibility.Collapsed;
            next.Visibility = viewport != null && viewport.HorizontalOffset + .5 < viewport.ScrollableWidth
                ? Visibility.Visible : Visibility.Collapsed;
        }

        void Leave()
        {
            if (viewport == null) return;
            viewport.ViewChanged -= Scrolled;
            viewport.UnregisterPropertyChangedCallback(ScrollViewer.ScrollableWidthProperty, widthToken);
            viewport = null;
            Refresh();
        }

        void Page(int direction)
        {
            if (viewport == null) return;
            var target = viewport.HorizontalOffset + direction * .9 * viewport.ViewportWidth;
            viewport.ChangeView(Math.Clamp(target, 0, viewport.ScrollableWidth), null, null, !preferences.AnimationsEnabled);
        }
    }

    private static ScrollViewer? RowViewport(GridView row)
    {
        for (DependencyObject? node = row.ItemsPanelRoot; node != null && node != row; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer scroll) return scroll;
        return null;
    }

    private void LiftContinuation(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType == PointerDeviceType.Touch || !preferences.AnimationsEnabled) return;
        var card = (FrameworkElement)sender;
        card.CenterPoint = new Vector3(card.ActualSize / 2, 0);
        card.ScaleTransition ??= new Vector3Transition { Duration = TimeSpan.FromMilliseconds(160) };
        card.Scale = new Vector3(1.045f, 1.045f, 1);
    }

    private void LowerContinuation(object sender, PointerRoutedEventArgs args)
    {
        var card = (FrameworkElement)sender;
        if (!preferences.AnimationsEnabled) card.ScaleTransition = null;
        card.Scale = Vector3.One;
    }

    private void ResetContinuation(object sender, RoutedEventArgs args)
    {
        var card = (FrameworkElement)sender;
        card.ScaleTransition = null;
        card.Scale = Vector3.One;
    }
}
