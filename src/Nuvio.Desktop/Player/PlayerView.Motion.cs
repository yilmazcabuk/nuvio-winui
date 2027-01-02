using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private void ConfigureTransitions(bool enabled)
    {
        // Let WinUI retain the visuals during collapse. Hit testing, focus, visibility and
        // playback deadlines change immediately, even if a fade reverses halfway through.
        var compositor = ElementCompositionPreview.GetElementVisual(Header).Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new(.25f, .1f), new(.25f, 1));
        var easeOut = compositor.CreateCubicBezierEasingFunction(new(.2f, .8f), new(.2f, 1));

        // The parent already fades. Hold the controls for the same duration instead of
        // removing their visuals in the first frame and fading just the gradients.
        var hold = enabled ? Fade(DesktopMotion.Fast, 1, 1) : null;
        ElementCompositionPreview.SetImplicitHideAnimation(TopBar, hold);
        ElementCompositionPreview.SetImplicitHideAnimation(Footer, hold);
        Overlay(PauseInfo, DesktopMotion.Normal, DesktopMotion.Fast);
        Overlay(Guide, DesktopMotion.Normal, DesktopMotion.Fast);
        Overlay(Opening, DesktopMotion.Fast, DesktopMotion.Fast);
        Overlay(SeekPoint, 120, 120);
        // Reveal the preview as one unit. Replacing frames during a scrub stays instant.
        Overlay(SeekBubble, 120, 120);
        Overlay(StallActions, DesktopMotion.Fast, 100);
        foreach (var rail in new[] { Played, SeekRail })
        {
            rail.ScaleTransition = enabled ? new Vector3Transition { Duration = TimeSpan.FromMilliseconds(120) } : null;
        }
        Overlay(SkipPrompt, DesktopMotion.Normal, DesktopMotion.Fast, "Scale", new(.96f, .96f, 1), Vector3.One);
        Overlay(MessagePanel, DesktopMotion.Normal, DesktopMotion.Fast, "Translation", new(0, -6, 0), Vector3.Zero);

        foreach (var button in TransportButtons())
        {
            if (button.Content is not UIElement icon) continue;
            icon.ScaleTransition = enabled ? new Vector3Transition { Duration = TimeSpan.FromMilliseconds(120) } : null;
            // The pointer can already be over a button when animations are re-enabled.
            if (enabled) UpdateIconScale(button, button.IsPointerOver, button.IsPressed);
            else icon.Scale = Vector3.One;
        }

        ScalarKeyFrameAnimation Fade(int millis, float from, float to)
        {
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.Target = "Opacity";
            fade.Duration = TimeSpan.FromMilliseconds(millis);
            fade.InsertKeyFrame(0, from);
            fade.InsertKeyFrame(1, to, ease);
            return fade;
        }

        void Overlay(UIElement target, int enter, int exit, string? property = null,
            Vector3 hidden = default, Vector3 visible = default)
        {
            ElementCompositionPreview.SetImplicitShowAnimation(target, enabled ? Transition(true) : null);
            ElementCompositionPreview.SetImplicitHideAnimation(target, enabled ? Transition(false) : null);
            if (!enabled)
            {
                var visual = ElementCompositionPreview.GetElementVisual(target);
                visual.Opacity = 1;
                if (property == "Scale") visual.Scale = Vector3.One;
                if (property == "Translation") visual.Properties.InsertVector3(property, Vector3.Zero);
            }

            ICompositionAnimationBase Transition(bool show)
            {
                var fade = show ? Fade(enter, 0, 1) : Fade(exit, 1, 0);
                if (property == null) return fade;
                var group = compositor.CreateAnimationGroup();
                group.Add(fade);
                var transform = compositor.CreateVector3KeyFrameAnimation();
                transform.Target = property;
                transform.Duration = fade.Duration;
                transform.InsertKeyFrame(0, show ? hidden : visible);
                transform.InsertKeyFrame(1, show ? visible : hidden, easeOut);
                group.Add(transform);
                return group;
            }
        }
    }

    private IEnumerable<Button> TransportButtons() =>
        Header.Children.OfType<Button>().Append(ClosePlayer).Append(Mute)
            .Concat(Transport.Children.OfType<Button>()).Concat(Tools.Children.OfType<Button>());

    private void RegisterButtonMotion()
    {
        ElementCompositionPreview.SetIsTranslationEnabled(MessagePanel, true);
        SkipPrompt.SizeChanged += static (sender, _) =>
        {
            var button = (Button)sender;
            ElementCompositionPreview.GetElementVisual(button).CenterPoint = new(button.ActualSize, 0);
        };
        foreach (var button in TransportButtons())
        {
            button.RegisterPropertyChangedCallback(Button.IsPressedProperty, ScaleIcon);
            button.RegisterPropertyChangedCallback(Button.IsPointerOverProperty, ScaleIcon);
        }

        static void ScaleIcon(DependencyObject sender, DependencyProperty property)
        {
            var button = (Button)sender;
            UpdateIconScale(button, button.IsPointerOver, button.IsPressed);
        }
    }

    // The shared button template already compresses on press. Only lift the icon on hover.
    private static void UpdateIconScale(Button button, bool pointerOver, bool pressed)
    {
        if (button.Content is not UIElement { ScaleTransition: not null } icon) return;
        float scale = pointerOver && !pressed ? 1.03f : 1;
        icon.CenterPoint = new(icon.ActualSize / 2, 0);
        icon.Scale = new(scale, scale, 1);
    }

    private bool AnimatePanels => _overlay.Animate && DesktopMotion.EffectsEnabled && !_detached;

    private void StopPanelMotion()
    {
        _panelAnimation?.Stop();
        _sourceAnimation?.Stop();
        _panelAnimation = _sourceAnimation = null;
    }

    private void EnterPanel(bool opening)
    {
        if (!AnimatePanels) return;
        var motion = _panelAnimation = new Storyboard { FillBehavior = FillBehavior.Stop };
        var side = _subtitleMenu != null;
        var transform = side ? SubtitleTransform : PanelTransform;
        if (opening) DesktopMotion.Tween(motion, ModalShade, "Opacity", 0, 1, DesktopMotion.Fast);
        DesktopMotion.Tween(motion, side ? SubtitleCard : PanelCard, "Opacity", 0, 1, DesktopMotion.Fast);

        // Compress along the travel axis, then settle once. XAML mirrors the
        // trailing edge of the subtitle card in right-to-left layouts.
        DesktopMotion.Tween(motion, transform, side ? "TranslateX" : "TranslateY", 14, 0, DesktopMotion.Normal);
        DesktopMotion.Tween(motion, transform, side ? "ScaleY" : "ScaleX", .985, 1, DesktopMotion.Normal);
        var stretch = new DoubleAnimationUsingKeyFrames();
        stretch.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = .96 });
        stretch.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            KeyTime = TimeSpan.FromMilliseconds(170), Value = 1.005, KeySpline = DesktopMotion.StandardSpline()
        });
        stretch.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            KeyTime = TimeSpan.FromMilliseconds(270), Value = 1, KeySpline = DesktopMotion.FastOutSlowIn()
        });
        Storyboard.SetTarget(stretch, transform);
        Storyboard.SetTargetProperty(stretch, side ? "ScaleX" : "ScaleY");
        motion.Children.Add(stretch);
        motion.Begin();
    }

    // Only the new page moves. The shade, back/close buttons and focus stay put.
    private void RevealPanelPage(FrameworkElement body, bool forward)
    {
        StopPanelMotion();
        if (!AnimatePanels) return;
        var motion = _panelAnimation = new Storyboard { FillBehavior = FillBehavior.Stop };
        if (body == PanelRows) RevealPagePart(PanelTitle);
        RevealPagePart(body);
        motion.Begin();

        void RevealPagePart(FrameworkElement part)
        {
            if (part.RenderTransform is not TranslateTransform offset)
                part.RenderTransform = offset = new TranslateTransform();
            DesktopMotion.Tween(motion, offset, "X", forward ? 10 : -10, 0, DesktopMotion.Normal);
            DesktopMotion.Tween(motion, part, "Opacity", .25, 1, DesktopMotion.Fast);
        }
    }

    private static Storyboard FadeIn(UIElement target)
    {
        var storyboard = new Storyboard { FillBehavior = FillBehavior.Stop };
        DesktopMotion.Tween(storyboard, target, "Opacity", 0, 1, DesktopMotion.Fast,
            spline: new() { ControlPoint1 = new(0, 0), ControlPoint2 = new(.58, 1) });
        storyboard.Begin();
        return storyboard;
    }
}
