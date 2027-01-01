using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;
using Nuvio.Windows.Artwork;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Nuvio.Desktop.Artwork;

public enum AmbientArea { Home, Shelves, Browse, Details, Streams, Other }

/// <summary>Ambient light behind the copy. Only the compositor moves the gradient layers.</summary>
public sealed partial class ArtworkGlow : Grid
{
    private readonly SolidColorBrush scrim = (SolidColorBrush)App.Current.Resources["BackdropScrim"];
    private long colorCallback;
    private XamlRoot? root;
    private Grid? lights;
    private Storyboard? fading;
    private Grid? outgoing;
    private bool dusk;
    private bool useTheme;
    private UserControl? page;
    private long visibilityCallback;
    private CoverImage? source;
    private bool samplePending;
    private int version;

    public AmbientArea Area { get; set; }
    internal bool Suppressed
    {
        get;
        set { if (field != value) { field = value; Refresh(); } }
    }
    internal AmbientSettings? Preview
    {
        get;
        set { field = value; Refresh(); }
    }

    private AmbientSettings Options => Preview ?? ProfileAppearance.Ambient;
    private bool Enabled => !Suppressed && Options.Enabled && Options.Intensity > 0 && (Preview != null || Area switch
    {
        AmbientArea.Home or AmbientArea.Shelves => Options.Home,
        AmbientArea.Browse => Options.Browse,
        AmbientArea.Details => Options.Details,
        AmbientArea.Streams => Options.Streams,
        _ => Options.Other
    });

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
            ProfileAppearance.AmbientChanged += UpdateAppearance;
            // Back navigation keeps covered pages loaded with Visibility.Collapsed.
            for (var node = VisualTreeHelper.GetParent(this); node != null; node = VisualTreeHelper.GetParent(node))
                if (node is UserControl owner)
                {
                    page = owner;
                    visibilityCallback = owner.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => Refresh());
                    break;
                }
            DesktopMotion.ReducedChanged += Refresh;
            DesktopMotion.SystemSettings.AnimationsEnabledChanged += MotionChanged;
            colorCallback = scrim.RegisterPropertyChangedCallback(SolidColorBrush.ColorProperty, (_, _) => Refresh());
            var visual = ElementCompositionPreview.GetElementVisual(this);
            visual.Clip = visual.Compositor.CreateInsetClip();
            if (!dusk && Area is not (AmbientArea.Home or AmbientArea.Shelves) && Palette == null) UseTheme();
            UpdateAppearance();
        };
        Unloaded += (_, _) =>
        {
            Follow(null);
            ProfileAppearance.AmbientChanged -= UpdateAppearance;
            page?.UnregisterPropertyChangedCallback(VisibilityProperty, visibilityCallback);
            page = null;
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
        dusk = true;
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

    internal void UseTheme()
    {
        SetArtwork(ProfileAppearance.AmbientPalette);
        useTheme = true;
    }

    private void UpdateAppearance()
    {
        if (useTheme) UseTheme();
        Refresh();
    }

    // Sample the decoded image the user actually sees. A recycled poster can
    // change source without another pointer event, or leave the viewport entirely.
    internal void Follow(CoverImage? image)
    {
        if (image == source) return;
        if (source != null)
        {
            source.PictureChanged -= PictureChanged;
            source.Unloaded -= SourceUnloaded;
        }
        source = image;
        if (source != null)
        {
            source.PictureChanged += PictureChanged;
            source.Unloaded += SourceUnloaded;
        }
        PictureChanged(image?.Picture != null);
    }

    private void SourceUnloaded(object sender, RoutedEventArgs args) => Follow(null);

    private void PictureChanged(bool ready)
    {
        version++;
        samplePending = ready;
        if (ready) SampleWhenVisible();
        else if (Area == AmbientArea.Shelves) SetArtwork(null);
        else UseTheme();
    }

    private bool CanSample => Enabled && Active && scrim.Color.A == 0 && root is { IsHostVisible: true } &&
        page?.Visibility != Visibility.Collapsed;

    private async void SampleWhenVisible()
    {
        if (!samplePending || !CanSample) return;
        samplePending = false;
        var request = version;
        // Coalesce movement across a shelf before doing a GPU readback.
        await Task.Delay(DesktopMotion.Fast);
        if (request != version || source == null) return;
        if (!CanSample) { samplePending = true; return; }
        var colors = await source.SamplePaletteAsync();
        if (request != version) return;
        if (colors.HasValue || Area == AmbientArea.Shelves) SetArtwork(colors);
        else UseTheme();
    }

    internal void SetArtwork(ArtworkPalette? palette)
    {
        useTheme = false;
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
        switch (Area)
        {
            case AmbientArea.Home:
                AddLight(.12, .17, .54, .59, colors.Primary, 116);
                AddLight(.07, .65, .6, .64, colors.Secondary, 114);
                AddLight(.74, .86, .62, .44, colors.Primary, 78);
                break;
            case AmbientArea.Shelves:
                AddLight(.19, .88, .74, .53, colors.Primary, 98);
                AddLight(.92, .74, .65, .59, colors.Secondary, 84);
                break;
            case AmbientArea.Details:
                AddLight(.84, .81, .79, .76, colors.Primary, 114);
                AddLight(.05, .76, .7, .78, colors.Secondary, 84);
                break;
            case AmbientArea.Streams:
                AddLight(.76, .28, .78, .86, colors.Primary, 115);
                AddLight(.02, .83, .73, .65, colors.Secondary, 87);
                break;
            default:
                var strength = Area == AmbientArea.Browse ? 112 : 66;
                AddLight(.18, .12, .74, .67, colors.Primary, (byte)strength);
                AddLight(.96, .53, .58, .78, colors.Secondary, (byte)(strength * .76));
                AddLight(.19, 1, .64, .48, colors.Primary, (byte)(strength * .5));
                break;
        }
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

    private static RadialGradientBrush LightBrush(double x, double y, double width, double height, int rgb, byte alpha)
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

    private bool CanAnimate => CanSample && Options.Motion && DesktopMotion.Enabled;
    private void HostChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Refresh();
    private void MotionChanged(UISettings sender, object args) => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        Visibility = Enabled && scrim.Color.A == 0 ? Visibility.Visible : Visibility.Collapsed;
        Opacity = Math.Clamp(Options.Intensity, 0, 100) / 100d;
        if (samplePending) SampleWhenVisible();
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
