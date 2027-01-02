using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml.Media;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;
using Windows.UI;

namespace Nuvio.Desktop;

public sealed partial class MainWindow
{
    private void ApplyWindowAppearance(AppearanceCustomization appearance)
    {
        Viewport.ApplyScale(appearance.Scale);
        var surface = (SolidColorBrush)App.Current.Resources["Surface"];
        var style = appearance.Background;
        try
        {
            if (style == BackgroundStyle.Mica && MicaController.IsSupported())
                SystemBackdrop = SystemBackdrop as MicaBackdrop ?? new MicaBackdrop();
            else if (style == BackgroundStyle.Acrylic && DesktopAcrylicController.IsSupported())
                SystemBackdrop = SystemBackdrop as DesktopAcrylicBackdrop ?? new DesktopAcrylicBackdrop();
            else if (SystemBackdrop != null) SystemBackdrop = null;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            SystemBackdrop = null;
        }
        var color = surface.Color;
        if (style == BackgroundStyle.Gradient)
        {
            var accent = ((SolidColorBrush)App.Current.Resources["Accent"]).Color;
            Root.Background = new LinearGradientBrush
            {
                StartPoint = new(0, 0), EndPoint = new(1, 1),
                GradientStops =
                {
                    new() { Color = Color.FromArgb(255, Tint(color.R, accent.R), Tint(color.G, accent.G), Tint(color.B, accent.B)) },
                    new() { Color = color, Offset = .8 }
                }
            };
        }
        else Root.Background = SystemBackdrop == null ? surface :
            new SolidColorBrush(Color.FromArgb(125, color.R, color.G, color.B));
        ScheduleCaptionRefresh();

        static byte Tint(byte channel, byte accent) => (byte)((channel * 7 + accent) / 8);
    }
}
