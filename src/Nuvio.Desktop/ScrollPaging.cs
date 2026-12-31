using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Nuvio.Desktop;

/// <summary>Ask for another page when the visible viewport is within half a screen of the end.</summary>
internal sealed class ScrollPaging
{
    private readonly FrameworkElement host;
    private readonly bool horizontal;
    private readonly Action request;
    private ScrollViewer? viewer;
    private long extentToken;
    private bool queued;
    private bool waitingForPanel;

    public ScrollPaging(FrameworkElement host, bool horizontal, Action request)
    {
        this.host = host;
        this.horizontal = horizontal;
        this.request = request;
        host.Loaded += (_, _) => Check();
        host.Unloaded += (_, _) => Detach();
        host.SizeChanged += (_, _) => Check();
        // Home shelves can enter the vertical feed without a horizontal scroll event.
        if (horizontal) host.EffectiveViewportChanged += (_, args) =>
        {
            var visible = args.EffectiveViewport;
            if (visible.Height > 0 && visible.Y + visible.Height > 0 && visible.Y < host.ActualHeight) Check();
        };
        Check();
    }

    private DependencyProperty Extent => horizontal ? ScrollViewer.ScrollableWidthProperty : ScrollViewer.ScrollableHeightProperty;

    // Follow the panel's ancestors so a nested scroller in a list header cannot drive paging.
    internal static ScrollViewer? Viewport(ListViewBase list)
    {
        for (DependencyObject? node = list.ItemsPanelRoot; node != null && node != list; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer scroll) return scroll;
        return null;
    }

    private void Detach()
    {
        if (waitingForPanel)
        {
            host.LayoutUpdated -= PanelReady;
            waitingForPanel = false;
        }
        if (viewer == null) return;
        viewer.ViewChanged -= Scrolled;
        viewer.UnregisterPropertyChangedCallback(Extent, extentToken);
        viewer = null;
    }

    private void PanelReady(object? sender, object args)
    {
        if (host is ListViewBase list && Viewport(list) == null) return;
        Detach();
        Check();
    }

    private void Scrolled(object? sender, ScrollViewerViewChangedEventArgs args)
    {
        if (viewer != null && NearEnd(viewer)) Check();
    }

    public void Check()
    {
        if (queued || !host.IsLoaded) return;
        queued = host.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, Evaluate);
    }

    private void Evaluate()
    {
        queued = false;
        if (!host.IsLoaded || host.Visibility != Visibility.Visible || host.ActualWidth <= 0 || host.ActualHeight <= 0) return;
        var current = host is ListViewBase list ? Viewport(list) : host as ScrollViewer;
        // Replacing a query can briefly remove ItemsPanelRoot without unloading or
        // resizing the grid. Reconnect after layout realizes its replacement panel.
        if (current == null && host is ListViewBase)
        {
            if (!waitingForPanel)
            {
                Detach();
                waitingForPanel = true;
                host.LayoutUpdated += PanelReady;
            }
            return;
        }
        if (viewer != current)
        {
            Detach();
            viewer = current;
            if (viewer == null) return;
            viewer.ViewChanged += Scrolled;
            extentToken = viewer.RegisterPropertyChangedCallback(Extent, (_, _) => Check());
        }
        if (viewer == null || !NearEnd(viewer)) return;
        // A synchronous append can queue another check before its rows have been measured.
        host.UpdateLayout();
        if (viewer != null && NearEnd(viewer)) request();
    }

    private bool NearEnd(ScrollViewer scroll)
    {
        var size = horizontal ? scroll.ViewportWidth : scroll.ViewportHeight;
        var remaining = horizontal ? scroll.ScrollableWidth - scroll.HorizontalOffset :
            scroll.ScrollableHeight - scroll.VerticalOffset;
        return size > 0 && remaining <= Math.Min(size / 2, 480);
    }
}
