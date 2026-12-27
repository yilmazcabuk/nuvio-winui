using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Nuvio.Windows.Integration;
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
                var (x, y) = (AppWindow.Position.X, AppWindow.Position.Y);
                int w = Math.Min(work.Width, AppWindow.Size.Width), h = Math.Min(work.Height, AppWindow.Size.Height);
                // The original monitor may have disappeared while the window was hidden.
                if (x + w < work.X + 64 || x > work.X + work.Width - 64 || y < work.Y || y > work.Y + work.Height - 48)
                    AppWindow.MoveAndResize(new RectInt32(work.X + (work.Width - w) / 2, work.Y + (work.Height - h) / 2, w, h));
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
