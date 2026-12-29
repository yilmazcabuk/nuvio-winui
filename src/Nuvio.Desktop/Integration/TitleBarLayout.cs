using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace Nuvio.Desktop;

/// <summary>Reserve the caption area for controls and let backdrops extend through it.</summary>
public sealed class TitleBarLayout : ObservableObject
{
    private Thickness inset;
    public Thickness Inset => inset;
    public Thickness BackdropMargin => new(0, -inset.Top, 0, 0);

    // Modal dialogs need their own field in the popup's focus scope.
    internal (TitleBarSearchBox Field, ITitleBarSearch Page)? DialogSearch { get; private set; }
    internal event Action? DialogSearchChanged;

    internal void SetDialogSearch((TitleBarSearchBox Field, ITitleBarSearch Page)? search)
    {
        DialogSearch = search;
        DialogSearchChanged?.Invoke();
    }

    internal void SetHeight(double height)
    {
        if (SetProperty(ref inset, new Thickness(0, height, 0, 0), nameof(Inset)))
            OnPropertyChanged(nameof(BackdropMargin));
    }

    // During minimize/restore Windows can temporarily report zero for both insets.
    // Cache logical sizes only and never replace usable geometry with that transient state.
    internal (double Left, double Right, double Height) Metrics { get; private set; }

    internal bool MeasureCaption(int left, int right, int height, double scale)
    {
        if (left + right <= 0 || height <= 0 || scale <= 0) return false;
        Metrics = (left / scale, right / scale, Math.Ceiling(height / scale));
        return true;
    }

    internal static double SearchHeight(double textScale) => Math.Max(42, Math.Ceiling(12 + 20 * textScale));

    internal static (double X, double Y, double Width, bool Below) PlaceSearch(
        double window, double start, double end, double captionHeight, double fieldHeight)
    {
        var (x, width) = SearchBounds(window, start, end);
        // Use the same focusable field on a second row when a caption would leave
        // no useful editing space, no drag area, or insufficient room for scaled text.
        if (width < 160 || end - start - width < 32 || fieldHeight > captionHeight - 4)
        {
            var rowWidth = Math.Clamp(window - 24, 0, 480);
            return ((window - rowWidth) / 2, captionHeight + 4, rowWidth, true);
        }
        return (x, (captionHeight - fieldHeight) / 2, width, false);
    }

    internal static (double X, double Width) SearchBounds(double window, double start, double end)
    {
        // Center on the window at desktop widths. At compact widths, shift only as far as
        // necessary to keep a usable field between Back and the profile picture.
        var available = Math.Max(0, end - start);
        var centered = 2 * Math.Min(window / 2 - start, end - window / 2);
        var width = Math.Min(available, Math.Clamp(centered, 180, 480));
        return (Math.Max(start, Math.Min((window - width) / 2, end - width)), width);
    }
}
