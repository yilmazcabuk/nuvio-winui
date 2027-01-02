using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private readonly Dictionary<(string Title, string Video), double> lastProgress = [];

    private sealed record CheckpointTween((string Title, string Video) Key, double Target, Storyboard Change, Action Stop);

    private void RebindProgress(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender.IsLoaded) UpdateProgress((ProgressBar)sender);
    }

    private void ShowProgress(object sender, RoutedEventArgs args) => UpdateProgress((ProgressBar)sender);

    private void HideProgress(object sender, RoutedEventArgs args)
    {
        if (((ProgressBar)sender).Tag is CheckpointTween tween) tween.Stop();
    }

    private void UpdateProgress(ProgressBar bar)
    {
        var previous = bar.Tag as CheckpointTween;
        if (bar.DataContext is not ContinuationCard card || !card.Entry.CanResume ||
            card.Entry.Progress?.Session is not { } session)
        {
            previous?.Stop();
            return;
        }

        // Keep an in-flight checkpoint when artwork or metadata refreshes. When a newer
        // checkpoint arrives for that video, start from the position currently on screen.
        var key = (session.ParentMetaId, session.VideoId);
        var target = card.Percent;
        bool animate = ShowingHome && DesktopMotion.EffectsEnabled;
        if (animate && previous != null && previous.Key == key && previous.Target == target) return;
        var start = previous != null && previous.Key == key ? bar.Value : lastProgress.GetValueOrDefault(key, target);
        previous?.Stop();
        lastProgress[key] = target;
        if (start == target || !animate) return;

        var change = new Storyboard { FillBehavior = FillBehavior.Stop };
        DesktopMotion.Tween(change, bar, "Value", start, target, DesktopMotion.Normal, dependent: true);
        bar.Tag = new CheckpointTween(key, target, change, Stop);
        change.Completed += (_, _) => Stop();
        DesktopMotion.EffectsChanged += Stop;
        change.Begin();

        void Stop()
        {
            DesktopMotion.EffectsChanged -= Stop;
            if ((bar.Tag as CheckpointTween)?.Change != change) return;
            bar.Tag = null;
            change.Stop();
        }
    }

    private void ConfigureContinuationRow(Grid shelf, GridView row, Button previous, Button next)
    {
        // Only observe the virtualized viewport while the mouse is over this shelf.
        ScrollViewer? viewport = null;
        long widthToken = 0;
        shelf.PointerEntered += (_, args) =>
        {
            if (args.Pointer.PointerDeviceType == PointerDeviceType.Touch || viewport != null) return;
            viewport = ScrollPaging.Viewport(row);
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
            ShowArrow(previous, viewport is { HorizontalOffset: > .5 });
            ShowArrow(next, viewport != null && viewport.HorizontalOffset + .5 < viewport.ScrollableWidth);
        }

        static void ShowArrow(Button arrow, bool show)
        {
            if ((arrow.Visibility == Visibility.Visible) == show) return;
            arrow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) DesktopMotion.Reveal(arrow);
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
        viewport.ChangeView(Math.Clamp(target, 0, viewport.ScrollableWidth), null, null, !DesktopMotion.EffectsEnabled);
        }
    }
}
