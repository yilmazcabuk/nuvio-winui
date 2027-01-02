using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Nuvio.Desktop.Settings;

/// <summary>Measure at the user's effective viewport so responsive layouts still reflow.</summary>
public sealed class ProfileViewport : Panel
{
    internal double Factor { get; private set; } = 1;

    internal void ApplyScale(int percent)
    {
        if (Factor == percent / 100d) return;
        Factor = percent / 100d;
        foreach (var child in Children)
            child.RenderTransform = new ScaleTransform { ScaleX = Factor, ScaleY = Factor };
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var viewport = new Size(availableSize.Width / Factor, availableSize.Height / Factor);
        foreach (var child in Children) child.Measure(viewport);
        return availableSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var viewport = new Rect(0, 0, finalSize.Width / Factor, finalSize.Height / Factor);
        foreach (var child in Children) child.Arrange(viewport);
        return finalSize;
    }
}
