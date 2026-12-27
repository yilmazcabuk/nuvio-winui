using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Nuvio.Windows.Integration;
using Rectangle = System.Drawing.Rectangle;
using Windows.Graphics;

namespace Nuvio.Desktop;

public sealed partial class MainWindow
{
    private readonly Queue<AppLink> links = new();
    private readonly DispatcherTimer navigation = new() { Interval = TimeSpan.FromMilliseconds(200) };

    internal void ActivateLinks(IReadOnlyList<AppLink> incoming)
    {
        if (lifetime.IsCancellationRequested) return;
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter position)
        {
            if (position.State == OverlappedPresenterState.Minimized) position.Restore();
            if (position.State == OverlappedPresenterState.Restored)
            {
                var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
                var origin = AppWindow.Position;
                var size = AppWindow.Size;
                var current = new Rectangle(origin.X, origin.Y, size.Width, size.Height);
                var density = Nuvio.Windows.WindowMetrics.Density(WinRT.Interop.WindowNative.GetWindowHandle(this));
                var multiple = (size.Width > work.Width || size.Height > work.Height) && DisplayArea.FindAll().Count > 1;
                var next = Nuvio.Windows.WindowMetrics.RestoreBounds(current,
                    new Rectangle(work.X, work.Y, work.Width, work.Height), density, multiple);
                if (next != current)
                    AppWindow.MoveAndResize(new RectInt32(next.X, next.Y, next.Width, next.Height));
            }
        }
        Activate();
        AcceptLinks(incoming);
    }

    internal void AcceptLinks(IReadOnlyList<AppLink> incoming)
    {
        if (logout is { IsCompleted: false } || !stopping.IsCompleted) return;
        foreach (var link in incoming.Take(8 - links.Count)) links.Enqueue(link);
        if (browser != null && links.Count > 0) navigation.Start();
    }

    private void Navigate(object? sender, object args)
    {
        if (browser != null && links.TryPeek(out var link) && browser.TryNavigate(link)) links.Dequeue();
        if (links.Count == 0 || browser == null) navigation.Stop();
    }

    private void ClearLinks()
    {
        navigation.Stop();
        links.Clear();
    }
}
