using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Nuvio.Desktop;

/// <summary>A local reflection on a single capsule. The shared acrylic and XAML hit targets stay untouched.</summary>
internal sealed class GlassLight
{
    private readonly Border surface;
    private readonly Func<bool>? allowed;
    private ShapeVisual? light;
    private CompositionRadialGradientBrush? fill, edge;
    private bool inside;

    internal static GlassLight Attach(Border surface, FrameworkElement? input = null, Func<bool>? allowed = null) =>
        new(surface, input ?? surface, allowed);

    private GlassLight(Border surface, FrameworkElement input, Func<bool>? allowed)
    {
        this.surface = surface;
        this.allowed = allowed;
        // Navigation's backplates sit behind sibling buttons. Listen on the shared
        // container and use coordinates local to each plate, including in RTL.
        input.PointerEntered += Track;
        input.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Track), true);
        input.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Press), true);
        input.PointerExited += (_, _) => Leave();
        input.PointerCanceled += (_, _) => Leave();
        surface.SizeChanged += (_, _) => Reset();
        surface.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Reset());
        DesktopMotion.WatchEffects(surface, Reset);
    }

    private void Track(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Touch)
            Follow(args.GetCurrentPoint(surface).Position.ToVector2());
    }

    private void Press(object sender, PointerRoutedEventArgs args) =>
        Follow(args.GetCurrentPoint(surface).Position.ToVector2(), pressed: true,
            touch: args.Pointer.PointerDeviceType == PointerDeviceType.Touch);

    internal void Follow(Vector2 point, bool pressed = false, bool touch = false)
    {
        var size = surface.ActualSize;
        if (point.X < 0 || point.Y < 0 || point.X >= size.X || point.Y >= size.Y)
        {
            Leave();
            return;
        }
        if (!inside && (!surface.IsLoaded || surface.Visibility != Visibility.Visible ||
            !DesktopMotion.EffectsEnabled || !DesktopMotion.SystemSettings.AdvancedEffectsEnabled ||
            allowed?.Invoke() == false)) return;
        if (light == null) CreateLight(size);
        // Moving the two gradient centers doesn't invalidate XAML layout or
        // allocate a new animation on every pointer sample.
        fill!.EllipseCenter = edge!.EllipseCenter = point;
        if (pressed || !inside) Fade(touch ? 0 : .62f, pressed);
        inside = !touch;
    }

    internal void Leave()
    {
        if (!inside) return;
        inside = false;
        Fade(0, false);
    }

    private void CreateLight(Vector2 size)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(surface).Compositor;
        var radius = Math.Min((float)surface.CornerRadius.TopLeft, Math.Min(size.X, size.Y) / 2);
        var geometry = compositor.CreateRoundedRectangleGeometry();
        geometry.Offset = new(.5f);
        geometry.Size = size - Vector2.One;
        geometry.CornerRadius = new(Math.Max(0, radius - .5f));
        var shape = compositor.CreateSpriteShape(geometry);
        var vertical = size.Y > size.X;
        shape.FillBrush = fill = Brush(38, 86, 58);
        shape.StrokeBrush = edge = Brush(205, 105, 70);
        shape.StrokeThickness = 1;
        light = compositor.CreateShapeVisual();
        light.Size = size;
        light.Opacity = 0;
        light.Shapes.Add(shape);
        ElementCompositionPreview.SetElementChildVisual(surface, light);
        DesktopMotion.SystemSettings.AdvancedEffectsEnabledChanged += TransparencyChanged;

        CompositionRadialGradientBrush Brush(byte alpha, float along, float across)
        {
            var brush = compositor.CreateRadialGradientBrush();
            brush.MappingMode = CompositionMappingMode.Absolute;
            brush.EllipseRadius = vertical ? new(across, along) : new(along, across);
            brush.ColorStops.Add(compositor.CreateColorGradientStop(0, Color.FromArgb(alpha, 255, 255, 255)));
            brush.ColorStops.Add(compositor.CreateColorGradientStop(1, Color.FromArgb(0, 255, 255, 255)));
            return brush;
        }
    }

    private void Fade(float target, bool pressed)
    {
        if (light == null) return;
        var compositor = light.Compositor;
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(pressed ? 280 : target == 0 ? 180 : 110);
        if (pressed) animation.InsertKeyFrame(.22f, 1);
        animation.InsertKeyFrame(1, target, compositor.CreateCubicBezierEasingFunction(new(.2f, 0), new(0, 1)));
        light.StartAnimation("Opacity", animation);
    }

    private void TransparencyChanged(UISettings settings, object args) => surface.DispatcherQueue.TryEnqueue(Reset);

    internal void Reset()
    {
        if (light == null) return;
        DesktopMotion.SystemSettings.AdvancedEffectsEnabledChanged -= TransparencyChanged;
        ElementCompositionPreview.SetElementChildVisual(surface, null);
        light.Dispose();
        light = null;
        fill = edge = null;
        inside = false;
    }
}
