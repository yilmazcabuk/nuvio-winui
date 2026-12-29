using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private double lastFeedOffset;

    private void TrackFeedOffset()
    {
        var previous = lastFeedOffset;
        var offset = lastFeedOffset = Feed.VerticalOffset;
        if (previous <= offset || offset != Feed.ScrollableHeight ||
            Feed.CurrentAnchor is not FrameworkElement anchor || anchor == Hero) return;

        // Near the end WinUI clamps the old offset to the shorter extent before
        // subtracting the removed shelf's height. Correct only the excess movement.
        double Top() => anchor.TransformToVisual(Feed).TransformPoint(default).Y;
        var expected = Top() - (previous - offset);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!anchor.IsLoaded || anchor.Visibility != Visibility.Visible ||
                Feed.ScrollableHeight != offset || Feed.VerticalOffset >= offset) return;
            var shift = Top() - expected;
            if (shift > 1) Feed.ChangeView(null, Math.Min(offset, Feed.VerticalOffset + shift), null, true);
        });
    }

    private void RouteShelfWheel(object sender, RoutedEventArgs args)
    {
        var panel = (ItemsStackPanel)sender;
        if (ItemsControl.GetItemsOwner(panel) is not GridView row || ScrollPaging.Viewport(row) is not { } viewport ||
            VisualTreeHelper.GetChildrenCount(viewport) == 0) return;

        // A horizontal ScrollViewer otherwise turns vertical wheel ticks into sideways motion.
        // Skip just that viewport, then let the feed process the original delta and inertia.
        var root = (UIElement)VisualTreeHelper.GetChild(viewport, 0);
        PointerRoutedEventArgs? held = null;
        PointerEventHandler resume = (_, wheel) =>
        {
            if (wheel != held) return;
            held = null;
            wheel.Handled = false;
        };
        root.PointerWheelChanged += Hold;
        row.AddHandler(PointerWheelChangedEvent, resume, true);
        panel.Unloaded += Detach;

        void Hold(object sender, PointerRoutedEventArgs wheel)
        {
            if (wheel.KeyModifiers != VirtualKeyModifiers.None ||
                wheel.GetCurrentPoint(root).Properties.IsHorizontalMouseWheel) return;
            held = wheel;
            wheel.Handled = true;
        }

        void Detach(object sender, RoutedEventArgs args)
        {
            root.PointerWheelChanged -= Hold;
            row.RemoveHandler(PointerWheelChangedEvent, resume);
            panel.Unloaded -= Detach;
        }
    }
}
