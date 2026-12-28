using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace Nuvio.Desktop;

/// <summary>WindowsMotion.kt and Tokens.kt, in effective pixels and milliseconds.</summary>
internal static class DesktopMotion
{
    internal const int Fast = 150, Normal = 220, Slow = 400;
    internal static readonly UISettings SystemSettings = new();
    internal static event Action? ReducedChanged;
    internal static bool Reduced
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            ReducedChanged?.Invoke();
        }
    }
    internal static bool Enabled => !Reduced && SystemSettings.AnimationsEnabled;

    // The final state is already laid out. Only the compositor moves the incoming group,
    // leaving bindings, focus, virtualization and the scroll position alone.
    internal static void Reveal(UIElement target, int milliseconds = Fast, float offsetX = 0, float offsetY = 0,
        float startScale = 1, int delay = 0, bool fastOutSlowIn = false, int? fadeMillis = null)
    {
        if (!Enabled || milliseconds <= 0) return;
        var visual = ElementCompositionPreview.GetElementVisual(target);
        var compositor = visual.Compositor;
        var easing = fastOutSlowIn
            ? compositor.CreateCubicBezierEasingFunction(new(.4f, 0), new(.2f, 1))
            : compositor.CreateCubicBezierEasingFunction(new(.2f, 0), new(0, 1));
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, (float)target.Opacity, easing);
        Play("Opacity", fade, fadeMillis ?? milliseconds);
        if (offsetX != 0 || offsetY != 0)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(target, true);
            var slide = compositor.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(0, new(offsetX, offsetY, 0));
            slide.InsertKeyFrame(1, Vector3.Zero, easing);
            Play("Translation", slide, milliseconds);
        }
        if (startScale != 1)
        {
            visual.CenterPoint = new(target.ActualSize / 2, 0);
            var zoom = compositor.CreateVector3KeyFrameAnimation();
            zoom.InsertKeyFrame(0, new(startScale, startScale, 1));
            zoom.InsertKeyFrame(1, Vector3.One, easing);
            Play("Scale", zoom, milliseconds);
        }

        void Play(string property, KeyFrameAnimation animation, int duration)
        {
            animation.Duration = TimeSpan.FromMilliseconds(duration);
            animation.DelayTime = TimeSpan.FromMilliseconds(delay);
            animation.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            animation.StopBehavior = AnimationStopBehavior.SetToFinalValue;
            visual.StartAnimation(property, animation);
        }
    }

    internal static KeySpline StandardSpline() => new() { ControlPoint1 = new(.2, 0), ControlPoint2 = new(0, 1) };
    internal static KeySpline FastOutSlowIn() => new() { ControlPoint1 = new(.4, 0), ControlPoint2 = new(.2, 1) };

    internal static void Tween(Storyboard storyboard, DependencyObject target, string property, double from, double to,
        int milliseconds, bool dependent = false, KeySpline? spline = null)
    {
        var animation = new DoubleAnimationUsingKeyFrames { EnableDependentAnimation = dependent };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = from });
        animation.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            KeyTime = TimeSpan.FromMilliseconds(milliseconds), Value = to, KeySpline = spline ?? StandardSpline()
        });
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
    }
}
