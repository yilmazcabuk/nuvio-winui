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
