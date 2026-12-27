using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace Nuvio.Desktop;

/// <summary>Reserve the caption area for controls and let backdrops extend through it.</summary>
public sealed class TitleBarLayout : ObservableObject
{
    private Thickness inset;
    public Thickness Inset => inset;
    public Thickness BackdropMargin => new(0, -inset.Top, 0, 0);

    internal void SetHeight(double height)
    {
        if (SetProperty(ref inset, new Thickness(0, height, 0, 0), nameof(Inset)))
            OnPropertyChanged(nameof(BackdropMargin));
    }
}
