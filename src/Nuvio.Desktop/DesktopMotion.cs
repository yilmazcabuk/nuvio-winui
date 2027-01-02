using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace Nuvio.Desktop;

/// <summary>WindowsMotion.kt and Tokens.kt, in effective pixels and milliseconds.</summary>
internal static class DesktopMotion
{
    internal const int Fast = 150, Normal = 220, Slow = 400;
    internal static readonly UISettings SystemSettings = new();
    internal static bool Reduced
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            effectsChanged?.Invoke();
        }
    }
    internal static bool Enabled => !Reduced && SystemSettings.AnimationsEnabled;

    // The scrim follows the live contrast palette, including changes on existing views.
    private static SolidColorBrush Scrim => (SolidColorBrush)App.Current.Resources["BackdropScrim"];
    internal static bool InContrast => Scrim.Color.A != 0 || Settings.ProfileAppearance.Contrast.HighContrast;
    internal static bool EffectsEnabled => Enabled && !InContrast;

    // One UI-thread subscription for the application. Keep the platform event
    // handlers independent of individual pages and recycled list items.
    private static Action? effectsChanged;
    private static bool observing;
    internal static event Action EffectsChanged
    {
        add
        {
            if (!observing)
            {
                var dispatcher = Scrim.DispatcherQueue;
                SystemSettings.AnimationsEnabledChanged += (_, _) => dispatcher.TryEnqueue(() => effectsChanged?.Invoke());
                Scrim.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => effectsChanged?.Invoke());
                observing = true;
            }
            effectsChanged += value;
        }
        remove => effectsChanged -= value;
    }

    internal static void WatchEffects(FrameworkElement owner, Action stop)
    {
        // Called while creating the view, before it enters the visual tree.
        owner.Loaded += (_, _) => EffectsChanged += Refresh;
        owner.Unloaded += (_, _) =>
        {
            EffectsChanged -= Refresh;
            stop();
        };

        void Refresh()
        {
            if (owner.IsLoaded && !EffectsEnabled) stop();
        }
    }

    private static readonly Dictionary<UIElement, Action> reveals = [];

    // The final state is already laid out. Only the compositor moves the incoming group,
    // leaving bindings, focus, virtualization and the scroll position alone.
    internal static void Reveal(UIElement target, int milliseconds = Fast, float offsetX = 0, float offsetY = 0,
        float startScale = 1, int delay = 0, bool fastOutSlowIn = false, int? fadeMillis = null)
    {
        if (reveals.TryGetValue(target, out var previous)) previous();
        if (!EffectsEnabled || milliseconds <= 0) return;
        var visual = ElementCompositionPreview.GetElementVisual(target);
        var compositor = visual.Compositor;
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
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
        reveals[target] = Stop;
        EffectsChanged += Stop;
        if (target is FrameworkElement element) element.Unloaded += OnUnloaded;
        batch.Completed += (_, _) => Untrack();
        batch.End();

        void OnUnloaded(object sender, RoutedEventArgs args) => Stop();

        bool Untrack()
        {
            if (reveals.GetValueOrDefault(target) != (Action)Stop) return false;
            reveals.Remove(target);
            EffectsChanged -= Stop;
            if (target is FrameworkElement element) element.Unloaded -= OnUnloaded;
            return true;
        }

        void Stop()
        {
            if (!Untrack()) return;
            visual.StopAnimation("Opacity");
            if (offsetX != 0 || offsetY != 0) visual.StopAnimation("Translation");
            if (startScale != 1) visual.StopAnimation("Scale");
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
        int milliseconds, bool dependent = false, KeySpline? spline = null) =>
        Keyframes(storyboard, target, property, from, (milliseconds, to, spline ?? StandardSpline()))
            .EnableDependentAnimation = dependent;

    internal static DoubleAnimationUsingKeyFrames Keyframes(Storyboard storyboard, DependencyObject target, string property,
        double from, params ReadOnlySpan<(int Milliseconds, double Value, KeySpline Spline)> frames)
    {
        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = from });
        foreach (var (time, value, spline) in frames)
            animation.KeyFrames.Add(new SplineDoubleKeyFrame
            {
                KeyTime = TimeSpan.FromMilliseconds(time), Value = value, KeySpline = spline
            });
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
        return animation;
    }
}
