using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Animation;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    // The desktop player uses controls.css timings independently of the Compose shell.
    private void ConfigureTransitions(bool enabled)
    {
        // Let WinUI retain the visuals during collapse. Hit testing, focus, visibility and
        // playback deadlines change immediately, even if a fade reverses halfway through.
        var compositor = ElementCompositionPreview.GetElementVisual(Header).Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new(.25f, .1f), new(.25f, 1));
        var easeOut = compositor.CreateCubicBezierEasingFunction(new(.2f, .8f), new(.2f, 1));

        // The parent already fades. Hold the controls for the same duration instead of
        // removing their visuals in the first frame and fading just the gradients.
        var hold = enabled ? Fade(160, 1, 1) : null;
        ElementCompositionPreview.SetImplicitHideAnimation(Header, hold);
        ElementCompositionPreview.SetImplicitHideAnimation(Footer, hold);
        Overlay(PauseInfo, 220, 180);
        Overlay(Guide, 300, 300);
        Overlay(Opening, 180, 180);
        Overlay(SeekPoint, 120, 120);
        Overlay(SeekBubble, 120, 120);
        Overlay(PreviewFrame, 110, 80);
        Overlay(StallActions, 140, 100);
        MediaTitle.OpacityTransition = enabled ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(120) } : null;
        foreach (var rail in new[] { Played, SeekRail })
        {
            rail.CenterPoint = new(0, 3, 0);
            rail.ScaleTransition = enabled ? new Vector3Transition { Duration = TimeSpan.FromMilliseconds(120) } : null;
        }
        Overlay(SkipPrompt, 300, 300, "Scale", new(.8f, .8f, 1), Vector3.One, 300);
        Overlay(MessagePanel, 260, 260, "Translation", new(0, -12, 0), Vector3.Zero, 280);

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
            Vector3 hidden = default, Vector3 visible = default, int duration = 0)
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
                transform.Duration = TimeSpan.FromMilliseconds(duration);
                transform.InsertKeyFrame(0, show ? hidden : visible);
                transform.InsertKeyFrame(1, show ? visible : hidden, easeOut);
                group.Add(transform);
                return group;
            }
        }
    }

    private IEnumerable<Button> TransportButtons() =>
        Header.Children.OfType<Button>().Concat(Transport.Children.OfType<Button>()).Append(Mute);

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

    // Scale the contents only so a press at the edge stays inside the original hit box.
    private static void UpdateIconScale(Button button, bool pointerOver, bool pressed)
    {
        if (button.Content is not UIElement { ScaleTransition: not null } icon) return;
        float scale = pressed ? (button.Name == nameof(PlayPause) ? .91f : .94f) : pointerOver ? 1.04f : 1;
        icon.CenterPoint = new(icon.ActualSize / 2, 0);
        icon.Scale = new(scale, scale, 1);
    }

    private Storyboard EnterPanel()
    {
        var storyboard = new Storyboard { FillBehavior = FillBehavior.Stop };
        var panel = _subtitleMenu == null ? PanelCard : SubtitleCard;
        var transform = _subtitleMenu == null ? PanelTransform : SubtitleTransform;
        foreach (var layer in new[] { ModalShade, panel })
            DesktopMotion.Tween(storyboard, layer, "Opacity", 0, 1, 180,
                spline: new() { ControlPoint1 = new(.25, .1), ControlPoint2 = new(.25, 1) });
        Slide("TranslateY", 14, 0);
        Slide("ScaleX", .985, 1);
        Slide("ScaleY", .985, 1);
        storyboard.Begin();
        return storyboard;

        void Slide(string property, double from, double to) =>
            DesktopMotion.Tween(storyboard, transform, property, from, to, 220,
                spline: new() { ControlPoint1 = new(.2, .8), ControlPoint2 = new(.2, 1) });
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
