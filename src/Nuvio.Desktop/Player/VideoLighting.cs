using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Nuvio.Application.Player;
using Windows.UI;

namespace Nuvio.Desktop.Player;

/// <summary>Two compositor-only strips, sized to the unused portions of the swap chain.</summary>
internal sealed class VideoLighting
{
    private readonly ContainerVisual layer;
    private readonly Strip first, last;

    internal VideoLighting(VideoSurface owner)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(owner).Compositor;
        layer = compositor.CreateContainerVisual();
        layer.RelativeSizeAdjustment = Vector2.One;
        first = new(layer);
        last = new(layer);
        ElementCompositionPreview.SetElementChildVisual(owner, layer);
    }

    internal void Hide() => layer.IsVisible = false;

    internal void Update(VideoAmbientFrame frame, int intensity, bool animate)
    {
        layer.Opacity = intensity / 100f;
        first.Update(frame, false, animate && layer.IsVisible);
        last.Update(frame, true, animate && layer.IsVisible);
        layer.IsVisible = true;
    }

    private sealed class Strip
    {
        private readonly SpriteVisual band;
        private readonly CompositionLinearGradientBrush colors;
        private readonly CompositionLinearGradientBrush fade;
        private bool? vertical;
        private float fraction;

        internal Strip(ContainerVisual parent)
        {
            var c = parent.Compositor;
            band = c.CreateSpriteVisual();
            colors = c.CreateLinearGradientBrush();
            fade = c.CreateLinearGradientBrush();
            foreach (float offset in new[] { .1f, .5f, .9f })
                colors.ColorStops.Add(c.CreateColorGradientStop(offset, Color.FromArgb(255, 0, 0, 0)));
            fade.ColorStops.Add(c.CreateColorGradientStop(0, Color.FromArgb(225, 0, 0, 0)));
            fade.ColorStops.Add(c.CreateColorGradientStop(.5f, Color.FromArgb(105, 0, 0, 0)));
            fade.ColorStops.Add(c.CreateColorGradientStop(1, Color.FromArgb(24, 0, 0, 0)));
            var mask = c.CreateMaskBrush();
            mask.Source = colors;
            mask.Mask = fade;
            band.Brush = mask;
            parent.Children.InsertAtTop(band);
        }

        internal void Update(VideoAmbientFrame frame, bool far, bool animate)
        {
            if (vertical != frame.Vertical || fraction != (float)frame.Fraction)
            {
                animate = false;
                vertical = frame.Vertical;
                fraction = (float)frame.Fraction;
                var along = frame.Vertical ? Vector2.UnitY : Vector2.UnitX;
                var across = frame.Vertical ? Vector2.UnitX : Vector2.UnitY;
                band.RelativeSizeAdjustment = along + across * fraction;
                band.RelativeOffsetAdjustment = new Vector3(far ? across * (1 - fraction) : Vector2.Zero, 0);
                colors.StartPoint = Vector2.Zero;
                colors.EndPoint = along;
                fade.StartPoint = far ? Vector2.Zero : across;
                fade.EndPoint = far ? across : Vector2.Zero;
            }
            var edge = far ? frame.Last : frame.First;
            Set(0, edge.Start);
            Set(1, edge.Middle);
            Set(2, edge.End);

            void Set(int index, int rgb)
            {
                var stop = colors.ColorStops[index];
                var next = Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                var previous = stop.Color;
                if (previous == next) return;
                stop.Color = next;
                if (!animate) return;
                var blend = band.Compositor.CreateColorKeyFrameAnimation();
                blend.Duration = TimeSpan.FromMilliseconds(380);
                blend.InsertKeyFrame(0, previous);
                blend.InsertKeyFrame(1, next);
                stop.StartAnimation(nameof(stop.Color), blend);
            }
        }
    }
}
