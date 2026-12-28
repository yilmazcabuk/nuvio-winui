using System.Numerics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private readonly Dictionary<(string Title, string Video), double> lastProgress = [];

    private void RebindProgress(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender.Tag is Storyboard previous)
        {
            previous.Stop();
            sender.Tag = null;
        }
        if (sender.IsLoaded) UpdateProgress((ProgressBar)sender);
    }

    private void ShowProgress(object sender, RoutedEventArgs args) => UpdateProgress((ProgressBar)sender);

    private void UpdateProgress(ProgressBar bar)
    {
        if (!ShowingHome || bar.DataContext is not ContinuationCard card ||
            !card.Entry.CanResume || card.Entry.Progress?.Session is not { } session) return;
        // Show the saved position immediately on first sight. Only tween the difference
        // after playback, never the recycled container's previous title or episode.
        var key = (session.ParentMetaId, session.VideoId);
        var target = card.Percent;
        var start = lastProgress.GetValueOrDefault(key, target);
        lastProgress[key] = target;
        if (start == target || !DesktopMotion.Enabled) return;
        var change = new Storyboard { FillBehavior = FillBehavior.Stop };
        DesktopMotion.Tween(change, bar, "Value", start, target, DesktopMotion.Normal, dependent: true);
        bar.Tag = change;
        change.Begin();
    }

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
            viewport.ChangeView(Math.Clamp(target, 0, viewport.ScrollableWidth), null, null, !DesktopMotion.Enabled);
        }
    }

    private static ScrollViewer? RowViewport(GridView row)
    {
        for (DependencyObject? node = row.ItemsPanelRoot; node != null && node != row; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer scroll) return scroll;
        return null;
    }

    private void LiftCard(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType == PointerDeviceType.Touch || !DesktopMotion.Enabled) return;
        var card = (FrameworkElement)sender;
        card.CenterPoint = new Vector3(card.ActualSize / 2, 0);
        SpringCard(card, 1.045f);
    }

    private void LowerCard(object sender, PointerRoutedEventArgs args)
    {
        var card = (FrameworkElement)sender;
        if (card.CenterPoint == Vector3.Zero) return;
        if (DesktopMotion.Enabled) SpringCard(card, 1);
        else ResetCard(card, args);
    }

    private void SpringCard(FrameworkElement card, float scale)
    {
        // Compose's non-bouncy, medium-low spring has stiffness 400 and a unit mass.
        var spring = ElementCompositionPreview.GetElementVisual(this).Compositor.CreateSpringVector3Animation();
        spring.Target = "Scale";
        spring.DampingRatio = 1;
        spring.Period = TimeSpan.FromSeconds(2 * Math.PI / Math.Sqrt(400));
        spring.FinalValue = new(scale, scale, 1);
        card.StartAnimation(spring);
    }

    private void ResetCard(object sender, RoutedEventArgs args)
    {
        var card = (FrameworkElement)sender;
        if (card.CenterPoint == Vector3.Zero) return;
        card.Scale = Vector3.One;
        card.CenterPoint = Vector3.Zero;
    }
}
