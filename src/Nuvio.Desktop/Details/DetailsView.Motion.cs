using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    private Storyboard? synopsisMotion, actionMotion;
    private bool metadataShown, actionsOpen;

    // One DetailsView belongs to one title. Returning from streams and refreshing
    // the provider can rebind the artwork, but must not replay the entrance.
    private void RevealBackdrop(bool ready)
    {
        if (!ready) return;
        Backdrop.PictureChanged -= RevealBackdrop;
        DesktopMotion.Reveal(Backdrop, DesktopMotion.Normal);
    }

    private void ShowRating(UIElement row, bool visible)
    {
        var reveal = IsLoaded && visible && row.Visibility == Visibility.Collapsed;
        row.Visibility = Show(visible);
        if (reveal) DesktopMotion.Reveal(row);
    }

    private void AnimateSynopsis()
    {
        var height = Synopsis.ActualHeight;
        var angle = SynopsisRotation.Angle;
        synopsisMotion?.Stop();
        synopsisMotion = null;
        Synopsis.MaxLines = _expanded ? 0 : 4;
        SynopsisRotation.Angle = _expanded ? 180 : 0;
        if (!DesktopMotion.Enabled || height <= 0 || Synopsis.ActualWidth <= 0) return;

        Synopsis.Measure(new(Synopsis.ActualWidth, double.PositiveInfinity));
        var target = Synopsis.DesiredSize.Height - Synopsis.Margin.Top - Synopsis.Margin.Bottom;
        var transition = synopsisMotion = new Storyboard();
        DesktopMotion.Tween(transition, Synopsis, "Height", height, Math.Max(0, target), DesktopMotion.Normal, dependent: true);
        DesktopMotion.Tween(transition, SynopsisRotation, "Angle", angle, SynopsisRotation.Angle, DesktopMotion.Normal);
        transition.Completed += (_, _) =>
        {
            if (transition != synopsisMotion) return;
            transition.Stop();
            synopsisMotion = null;
        };
        transition.Begin();
    }

    private void ClipActions(object sender, SizeChangedEventArgs args) =>
        ActionClip.Rect = new(0, 0, args.NewSize.Width, args.NewSize.Height);

    private void AnimateActions()
    {
        var compact = Grid.GetRow(SecondaryActions) == 1;
        var current = compact ? SecondaryActions.ActualHeight : SecondaryActions.ActualWidth;
        var reversing = actionMotion != null;
        actionMotion?.Stop();
        actionMotion = null;
        MoreRotation.Angle = actionsOpen ? 90 : 0;
        SecondaryActions.IsHitTestVisible = actionsOpen;
        foreach (Button action in SecondaryActions.Children) action.IsTabStop = actionsOpen;
        var animate = DesktopMotion.Enabled;
        SecondaryActions.Visibility = Show(actionsOpen || animate);
        if (!animate) return;

        // The compact layout reveals a second row. The wide layout gives space
        // back to Play as the action buttons close.
        SecondaryActions.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
        // DesiredSize includes the gap beside Play, while the animated size excludes it.
        var margin = SecondaryActions.Margin;
        var size = compact
            ? SecondaryActions.DesiredSize.Height - margin.Top - margin.Bottom
            : SecondaryActions.DesiredSize.Width - margin.Left - margin.Right;
        var end = actionsOpen ? 1d : 0d;
        var start = reversing && size > 0 ? Math.Clamp(current / size, 0, 1) : 1 - end;
        var transition = actionMotion = new Storyboard();
        Add(SecondaryActions, compact ? "Height" : "Width", 0, size, dependent: true);
        Add(SecondaryActions, "Opacity", 0, 1);
        Add(ActionScale, "ScaleX", .86, 1);
        Add(ActionScale, "ScaleY", .86, 1);
        Add(MoreRotation, "Angle", 0, 90);
        transition.Completed += (_, _) =>
        {
            if (transition == actionMotion) StopActionMotion();
        };
        transition.Begin();

        void Add(DependencyObject target, string property, double min, double max, bool dependent = false) =>
            DesktopMotion.Tween(transition, target, property, min + start * (max - min), min + end * (max - min),
                240, dependent, DesktopMotion.FastOutSlowIn());
    }

    private void StopActionMotion()
    {
        actionMotion?.Stop();
        actionMotion = null;
        SecondaryActions.Visibility = Show(actionsOpen);
    }

    private void StopMotion()
    {
        StopActionMotion();
        synopsisMotion?.Stop();
        synopsisMotion = null;
    }
}
