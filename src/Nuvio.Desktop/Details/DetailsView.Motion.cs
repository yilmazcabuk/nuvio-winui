using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Nuvio.Desktop.Details;

public sealed partial class DetailsView
{
    private Storyboard? synopsisMotion, logoMotion;
    private bool metadataShown, logoShown;
    private readonly Dictionary<FrameworkElement, Storyboard> actionMotion = [];

    private void AnimateAction(Button button, FrameworkElement icon, bool active)
    {
        // Reverse an unfinished change from its current size.
        var start = icon.RenderTransform is ScaleTransform previous ? previous.ScaleX : .82;
        StopFeedback(icon);
        if (!IsLoaded || !DesktopMotion.EffectsEnabled || Actions.Visibility != Visibility.Visible ||
            button.Visibility != Visibility.Visible) return;

        // Keep the button, focus rectangle and hit area fixed. The new glyph opens
        // slightly past its normal size on activation and settles back into place.
        icon.RenderTransformOrigin = new(.5, .5);
        var scale = new ScaleTransform();
        icon.RenderTransform = scale;
        var change = new Storyboard { FillBehavior = FillBehavior.Stop };
        foreach (var axis in new[] { "ScaleX", "ScaleY" })
        {
            var animation = new DoubleAnimationUsingKeyFrames();
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = start });
            if (active) animation.KeyFrames.Add(new SplineDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(105), Value = 1.08, KeySpline = DesktopMotion.StandardSpline()
            });
            animation.KeyFrames.Add(new SplineDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(active ? DesktopMotion.Normal : DesktopMotion.Fast),
                Value = 1, KeySpline = DesktopMotion.StandardSpline()
            });
            Storyboard.SetTarget(animation, scale);
            Storyboard.SetTargetProperty(animation, axis);
            change.Children.Add(animation);
        }
        StartFeedback(icon, change);
    }

    private void AnimateHistoryStatus()
    {
        StopFeedback(HistoryStatus);
        if (!IsLoaded || !DesktopMotion.EffectsEnabled) return;
        var lift = new TranslateTransform();
        HistoryStatus.RenderTransform = lift;
        var change = new Storyboard { FillBehavior = FillBehavior.Stop };
        DesktopMotion.Tween(change, lift, "Y", 4, 0, DesktopMotion.Normal);
        DesktopMotion.Tween(change, HistoryStatus, "Opacity", .7, 1, DesktopMotion.Fast);
        StartFeedback(HistoryStatus, change);
    }

    private void StartFeedback(FrameworkElement target, Storyboard change)
    {
        actionMotion[target] = change;
        change.Completed += (_, _) =>
        {
            if (actionMotion.GetValueOrDefault(target) == change) StopFeedback(target);
        };
        change.Begin();
    }

    private void StopFeedback(FrameworkElement target)
    {
        if (!actionMotion.Remove(target, out var change)) return;
        change.Stop();
        target.ClearValue(RenderTransformProperty);
    }

    private void StopDetailsMotion()
    {
        StopSynopsisMotion();
        StopLogoMotion();
        foreach (var target in actionMotion.Keys.ToArray()) StopFeedback(target);
    }

    private void SizeGradient(object sender, SizeChangedEventArgs args) => PositionGradient();

    private void PositionGradient()
    {
        var overlap = Compact ? 200 : 100;
        Canvas.SetTop(SupplementGradient, Hero.ActualHeight - overlap);
        SupplementGradient.Width = Supplement.ActualWidth;
        SupplementGradient.Height = Supplement.ActualHeight + overlap;
    }

    private void AttachGradientScroll(object sender, RoutedEventArgs args)
    {
        if (CanReadDetails)
            FollowPage(ElementCompositionPreview.GetScrollViewerManipulationPropertySet(PageScroll));
    }

    private void FollowPage(CompositionPropertySet page)
    {
        // Follow the content without clipping the fade to the scroll viewer or handling every scroll tick.
        ElementCompositionPreview.SetIsTranslationEnabled(SupplementGradient, true);
        var visual = ElementCompositionPreview.GetElementVisual(SupplementGradient);
        var scroll = visual.Compositor.CreateExpressionAnimation("page.Translation.Y");
        scroll.SetReferenceParameter("page", page);
        visual.StartAnimation("Translation.Y", scroll);

        // During elastic overscroll, stretch from the moving top edge just enough to fill the viewport.
        var stretch = visual.Compositor.CreateExpressionAnimation(
            "Max(1.0, (viewport.Size.Y - this.Target.Offset.Y - page.Translation.Y) / Max(1.0, this.Target.Size.Y))");
        stretch.SetReferenceParameter("viewport", ElementCompositionPreview.GetElementVisual(PageScroll));
        stretch.SetReferenceParameter("page", page);
        visual.StartAnimation("Scale.Y", stretch);
    }

    // One DetailsView belongs to one title. Returning from streams and refreshing
    // the provider can rebind the artwork, but must not replay the entrance.
    private void RevealBackdrop(bool ready)
    {
        if (!ready) return;
        Backdrop.PictureChanged -= RevealBackdrop;
        DesktopMotion.Reveal(Backdrop, DesktopMotion.Normal);
    }

    private void RevealLogo()
    {
        // Both layers share a fixed slot. Never fade the text while the image is still decoding.
        var fade = logoMotion = new Storyboard { FillBehavior = FillBehavior.Stop };
        DesktopMotion.Tween(fade, Heading, "Opacity", 1, 0, DesktopMotion.Fast);
        DesktopMotion.Tween(fade, TitleArtwork, "Opacity", 0, 1, DesktopMotion.Fast);
        fade.Completed += (_, _) =>
        {
            if (logoMotion == fade) StopLogoMotion();
        };
        fade.Begin();
    }

    private void StopLogoMotion()
    {
        logoMotion?.Stop();
        logoMotion = null;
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
        StopSynopsisMotion();
        Synopsis.MaxLines = _expanded ? 0 : 4;
        SynopsisRotation.Angle = _expanded ? 180 : 0;
        if (!DesktopMotion.EffectsEnabled || height <= 0 || Synopsis.ActualWidth <= 0) return;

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

    private void StopSynopsisMotion()
    {
        synopsisMotion?.Stop();
        synopsisMotion = null;
    }
}
