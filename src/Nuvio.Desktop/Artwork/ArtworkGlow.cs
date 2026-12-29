using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Nuvio.Windows.Artwork;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Nuvio.Desktop.Artwork;

/// <summary>Ambient light behind the copy. Only the compositor moves the gradient layers.</summary>
public sealed partial class ArtworkGlow : Grid
{
    private readonly SolidColorBrush scrim = (SolidColorBrush)App.Current.Resources["BackdropScrim"];
    private long colorCallback;
    private XamlRoot? root;
    private Grid? lights;
    private Storyboard? fading;
    private Grid? outgoing;

    internal ArtworkPalette? Palette { get; private set; }
    internal bool IsDrifting { get; private set; }
    internal bool Active
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Refresh();
        }
    } = true;

    public ArtworkGlow()
    {
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, global::Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        Loaded += (_, _) =>
        {
            root = XamlRoot;
            root.Changed += HostChanged;
            DesktopMotion.ReducedChanged += Refresh;
            DesktopMotion.SystemSettings.AnimationsEnabledChanged += MotionChanged;
            colorCallback = scrim.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => Refresh());
            var visual = ElementCompositionPreview.GetElementVisual(this);
            visual.Clip = visual.Compositor.CreateInsetClip();
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            if (root != null) root.Changed -= HostChanged;
            root = null;
            DesktopMotion.ReducedChanged -= Refresh;
            DesktopMotion.SystemSettings.AnimationsEnabledChanged -= MotionChanged;
            scrim.UnregisterPropertyChangedCallback(SolidColorBrush.ColorProperty, colorCallback);
            Refresh();
        };
    }

    // The bundled Dusk illustration is constant. Keep its night sky, rose clouds and
    // reflection in fixed positions relative to the copy, without sampling on startup.
    internal void UseDusk(bool signIn = false)
    {
        lights = new Grid();
        if (signIn)
        {
            AddLight(.72, .02, .48, .66, 0x453FD8, 98);
            AddLight(.56, .42, .30, .48, 0xEF647A, 65);
            AddLight(.66, .71, .36, .54, 0xA3408B, 58);
            AddLight(.95, .96, .44, .58, 0x2353CE, 71);
        }
        else
        {
            AddLight(.07, .12, .56, .69, 0x464BEE, 105);
            AddLight(.29, .46, .46, .58, 0xAE3F97, 68);
            AddLight(.17, .91, .55, .57, 0x114FC8, 77);
            AddLight(.82, .76, .39, .46, 0xDB455F, 39);
        }
        Children.Add(lights);
    }

    internal void SetArtwork(ArtworkPalette? palette)
    {
        if (Palette == palette) return;
        Palette = palette;
        if (lights != null)
        {
            SetDrift(false);
            FinishFade();
            outgoing = lights;
            lights = null;
            if (CanAnimate)
            {
                var fade = fading = new Storyboard { FillBehavior = FillBehavior.Stop };
                DesktopMotion.Tween(fade, outgoing, "Opacity", 1, 0, DesktopMotion.Slow);
                fade.Completed += (_, _) => { if (fading == fade) FinishFade(); };
                fade.Begin();
            }
            else FinishFade();
        }
        if (palette is not { } colors) return;
        lights = new Grid();
        AddLight(.12, .17, .54, .59, colors.Primary, 92);
        AddLight(.07, .65, .6, .64, colors.Secondary, 90);
        AddLight(.74, .86, .62, .44, colors.Primary, 61);
        Children.Add(lights);
        if (CanAnimate) DesktopMotion.Reveal(lights, DesktopMotion.Slow);
        Refresh();
    }

    private void FinishFade()
    {
        fading?.Stop();
        fading = null;
        if (outgoing != null) Children.Remove(outgoing);
        outgoing = null;
    }

    private void AddLight(double x, double y, double width, double height, int rgb, byte alpha)
    {
        // Overscan covers the full translation range. Clip the result to the host.
        lights!.Children.Add(new Border
        {
            Background = LightBrush(x, y, width, height, rgb, alpha),
            Margin = new Thickness(-40, -24, -40, -24)
        });
    }

    internal static RadialGradientBrush LightBrush(double x, double y, double width, double height, int rgb, byte alpha)
    {
        var brush = new RadialGradientBrush { Center = new(x, y), GradientOrigin = new(x, y), RadiusX = width, RadiusY = height };
        Stop(0, 1);
        Stop(.18, .92);
        Stop(.42, .61);
        Stop(.68, .235);
        Stop(.88, .045);
        Stop(1, 0);
        return brush;

        void Stop(double offset, double weight) => brush.GradientStops.Add(new GradientStop
        {
            Offset = offset,
            Color = Color.FromArgb((byte)(alpha * weight), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
        });
    }

    private bool CanAnimate => Active && root is { IsHostVisible: true } && scrim.Color.A == 0 && DesktopMotion.Enabled;
    private void HostChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Refresh();
    private void MotionChanged(UISettings sender, object args) => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        Visibility = scrim.Color.A == 0 ? Visibility.Visible : Visibility.Collapsed;
        var animate = CanAnimate;
        if (!animate)
        {
            FinishFade();
            if (lights != null && IsDrifting) ElementCompositionPreview.GetElementVisual(lights).StopAnimation("Opacity");
        }
        SetDrift(animate && lights != null);
    }

    private void SetDrift(bool enabled)
    {
        if (enabled == IsDrifting || lights == null) return;
        IsDrifting = enabled;
        for (int i = 0; i < lights.Children.Count; i++)
        {
            var layer = lights.Children[i];
            var visual = ElementCompositionPreview.GetElementVisual(layer);
            if (!enabled)
            {
                visual.StopAnimation("Translation");
                continue;
            }

            ElementCompositionPreview.SetIsTranslationEnabled(layer, true);
            var compositor = visual.Compositor;
            var movement = compositor.CreateVector3KeyFrameAnimation();
            movement.IterationBehavior = AnimationIterationBehavior.Forever;
            movement.StopBehavior = AnimationStopBehavior.SetToInitialValue;
            movement.Duration = TimeSpan.FromSeconds(16 + 2 * i);
            var ease = compositor.CreateCubicBezierEasingFunction(new(.42f, 0), new(.58f, 1));
            var offset = new Vector3(i % 2 == 0 ? 38 : -36, i < 2 ? -22 : 20, 0);
            movement.InsertKeyFrame(0, Vector3.Zero);
            movement.InsertKeyFrame(.25f, offset, ease);
            movement.InsertKeyFrame(.75f, -offset, ease);
            movement.InsertKeyFrame(1, Vector3.Zero, ease);
            visual.StartAnimation("Translation", movement);
        }
    }
}
