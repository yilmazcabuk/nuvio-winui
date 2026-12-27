using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Windows.UI;

namespace Nuvio.Desktop;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Nuvio.ico"));
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            var bar = AppWindow.TitleBar;
            var dark = Color.FromArgb(255, 13, 13, 13);
            bar.BackgroundColor = bar.ButtonBackgroundColor = dark;
            bar.InactiveBackgroundColor = bar.ButtonInactiveBackgroundColor = dark;
            bar.ForegroundColor = bar.ButtonForegroundColor = Microsoft.UI.Colors.White;
        }

        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var density = Nuvio.Windows.WindowMetrics.Density(WinRT.Interop.WindowNative.GetWindowHandle(this));
        var width = Math.Min((int)(1280 * density), area.Width);
        var height = Math.Min((int)(820 * density), area.Height);
        AppWindow.MoveAndResize(new RectInt32(
            area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }
}
