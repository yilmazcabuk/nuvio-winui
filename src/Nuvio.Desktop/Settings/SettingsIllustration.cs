using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Nuvio.Domain.Settings;
using global::Windows.UI;

namespace Nuvio.Desktop.Settings;

// Each miniature has a fixed coordinate system. The enclosing viewbox scales the
// drawing independently of the localized, text-scaled labels underneath it.
internal sealed class SettingsIllustration(double width, double height)
{
    private readonly Canvas canvas = new() { Width = width, Height = height };
    private static Brush Accent => (Brush)App.Current.Resources["Accent"];
    private static Brush Ink => (Brush)App.Current.Resources["AccentForeground"];
    private static SolidColorBrush Rgb(int rgb) =>
        new(Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    private void Place(FrameworkElement part, double x, double y)
    {
        Canvas.SetLeft(part, x);
        Canvas.SetTop(part, y);
        canvas.Children.Add(part);
    }

    private void Box(double x, double y, double w, double h, Brush fill, double radius = 3, double opacity = 1) =>
        Place(new Border { Width = w, Height = h, CornerRadius = new(radius), Background = fill, Opacity = opacity }, x, y);

    private void Symbol(string glyph, double x, double y, double size, Brush? foreground = null) =>
        Place(new FontIcon { Glyph = glyph, FontSize = size, Foreground = foreground ?? Ink, IsTextScaleFactorEnabled = false }, x, y);

    private FrameworkElement Screen(Brush background)
    {
        var screen = new Border
        {
            CornerRadius = new(6), BorderThickness = new(1), BorderBrush = Rgb(0x554f5d),
            Child = canvas, Background = background, FlowDirection = FlowDirection.LeftToRight
        };
        AutomationProperties.SetAccessibilityView(screen, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return screen;
    }

    internal static FrameworkElement Navigation(DesktopNavigationLayout navigation)
    {
        var art = new SettingsIllustration(230, 134);
        var side = navigation == DesktopNavigationLayout.Sidebar;
        var glass = Rgb(0x353740);
        var text = Rgb(0xe5e8f0);
        art.Box(6, 5, 30, 20, glass, 10);
        art.Symbol("\uE700", 15, 9, 12, text);
        art.Box(182, 5, 42, 20, glass, 10);
        art.Symbol("\uE721", 188, 9, 12, text);
        art.Box(205, 9, 12, 12, Accent, 6);
        if (side)
        {
            art.Box(6, 31, 20, 74, glass, 10);
            art.Box(8, 36, 16, 16, Accent, 8);
        }
        else
        {
            art.Box(78, 5, 74, 20, glass, 10);
            art.Box(82, 7, 18, 16, Accent, 8);
        }
        art.Symbol("\uE80F", side ? 10 : 85, side ? 38 : 9, 12);
        art.Place(new Grid
        {
            Children =
            {
                new Ellipse { Width = 12, Height = 12, Stroke = text, StrokeThickness = 1 },
                new Polygon { Points = [new(9.5, 2.5), new(7, 7), new(2.5, 9.5), new(5, 5)], Fill = text }
            }
        }, side ? 10 : 109, side ? 62 : 9);
        var libraryX = side ? 10 : 133;
        var libraryY = side ? 86 : 9;
        art.Box(libraryX + 3, libraryY, 6, 1, text);
        art.Box(libraryX + 1, libraryY + 2, 10, 1, text);
        art.Place(new Border { Width = 12, Height = 7, BorderBrush = text, BorderThickness = new(1), CornerRadius = new(1) },
            libraryX, libraryY + 4);
        art.Box(libraryX + 4, libraryY + 6, 4, 1, text);
        var x = side ? 32 : 10;
        var w = 220 - x;
        art.Box(x, 31, w, 43, Rgb(0x403b4e));
        art.Box(x + 10, 46, 71, 4, Rgb(0xcacbd6));
        art.Box(x + 10, 56, 42, 4, Rgb(0xaba9bf));
        int[] colors = [0x544364, 0x745069, 0x5f5b77, 0x79638c, 0x553b62];
        for (var i = 0; i < colors.Length; i++)
            art.Box(x + i * (w + 6) / 5.0, 81, (w - 24) / 5.0, 45, Rgb(colors[i]));
        return art.Screen(Rgb(0x17151e));
    }

    internal static FrameworkElement Theme(ProfileTheme theme)
    {
        var palette = ProfileAppearance.PaletteFor(theme);
        var accent = new SolidColorBrush(palette.Accent);
        var art = new SettingsIllustration(108, 62);
        art.Box(5, 7, 5, 48, accent);
        art.Box(23, 8, 44, 4, accent);
        art.Box(23, 16, 24, 2, accent, 1, .5);
        for (var i = 0; i < 3; i++)
            art.Box(23 + i * 27, 25, 23, 17, accent, 3, .24);
        art.Box(23, 51, 43, 3, accent, 2, .3);
        art.Box(23, 51, 31, 3, accent);
        art.Box(79, 48, 21, 8, accent, 4);
        return art.Screen(new SolidColorBrush(palette.Elevated));
    }

    private void Banner(int x, int w, int h, bool details = false)
    {
        var sky = new LinearGradientBrush
        {
            StartPoint = new(0, 0), EndPoint = new(.32, .84),
            GradientStops =
            {
                new GradientStop { Color = Rgb(0x5a427e).Color },
                new GradientStop { Color = Rgb(0xc27094).Color, Offset = .42 },
                new GradientStop { Color = Rgb(0xffae7d).Color, Offset = .8 }
            }
        };
        Box(x, 0, w, h, sky, 0);
        var sun = Math.Min(w * .17, h * .55);
        Place(new Ellipse { Width = sun, Height = sun, Fill = Rgb(0xffcd8f) }, x + .74 * w - sun / 2, .48 * h - sun / 2);
        Ridge(0xb46283, .46, .38, .47, .42, .56, .49, .57, .46, .52, .37, .42);
        Ridge(0x754473, .55, .48, .55, .51, .62, .57, .63, .55, .60, .49, .54);
        Ridge(0x4f315e, .63, .57, .65, .59, .69, .77, .7, .62, .66, .54, .58);
        Ridge(0x302047, .76, .66, .71, .81, .74, .83, .87, .79, .7, .65, .59);
        Ridge(0x181429, .81, .78, .82, .9, .86, .92, .9, .84, .8, .72, .74);
        Box(x, 0, w, h, new LinearGradientBrush
        {
            StartPoint = new(0, .5), EndPoint = new(.77, .5),
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(220, 19, 15, 35) },
                new GradientStop { Color = Color.FromArgb(0, 19, 15, 35), Offset = 1 }
            }
        }, 0);

        void Ridge(int color, params double[] elevations)
        {
            var points = new PointCollection { new(0, h) };
            for (int i = 0; i < elevations.Length; i++)
                points.Add(new(w * i / (double)(elevations.Length - 1), h * elevations[i]));
            points.Add(new(w, h));
            Place(new Polygon { Points = points, Fill = Rgb(color) }, x, 0);
        }

        var y = (h - 32) / 2;
        Box(x + 11, y, w * .43, 4, Rgb(0xfdf5fb));
        Box(x + 11, y + 8, w * .28, 3, Rgb(0xe5dbe9));
        Box(x + 11, y + 19, 29, 13, Accent, 7);
        Symbol("\uE768", x + 22, y + 22, 7);
        Box(x + 44, y + 19, 30, 13, Rgb(0x20212b), 7, .9);
        Symbol("\uE710", x + 48, y + 22, 7, Rgb(0xffffff));
        Symbol(details ? "\uE712" : "\uE946", x + 62, y + 22, 7, Rgb(0xffffff));
    }

    internal static FrameworkElement Home(HomeLayout layout)
    {
        var art = new SettingsIllustration(198, 126);
        var banner = layout switch { HomeLayout.Cinematic => 105, HomeLayout.Balanced => 79, _ => 45 };
        art.Banner(24, 174, banner);
        art.Box(4, 10, 16, 84, Rgb(0x292b32), 8);
        for (var i = 0; i < 5; i++)
            art.Box(8, 14 + i * 17, 8, 8, i == 1 ? Accent : Rgb(0x91949f), 4);
        int[] colors = [0x466368, 0x804454, 0x907033, 0x43587a, 0x634180, 0x626c49];
        for (var row = 0; row < (layout == HomeLayout.Compact ? 2 : 1); row++)
        for (var i = 0; i < colors.Length; i++)
            art.Box(30 + 28 * i, banner + 6 + row * 37, 23, Math.Min(32, 126 - banner - 6), Rgb(colors[(i + row * 4) % 6]));
        return art.Screen(Rgb(0x110f18));
    }

    internal static FrameworkElement Details(DetailsLayout layout)
    {
        var art = new SettingsIllustration(244, 150);
        var compact = layout == DetailsLayout.Compact;
        art.Banner(0, 244, compact ? 62 : 102, details: true);
        int[] skies = [0xdba7db, 0xf6a689, 0x8db5d4, 0xffbf77, 0x9c86b1, 0x9eb2de, 0xc493ca, 0xff9f7a];
        for (var i = 0; i < (compact ? 8 : 4); i++)
        {
            var sky = Rgb(skies[i]);
            var tile = new Grid { Width = 52, Height = 31, CornerRadius = new(3), Background = sky };
            tile.Children.Add(new Polygon
            {
                Points = [new(0, 16), new(15, 6 + i % 4 * 3), new(30, 15), new(43, 7), new(52, 10), new(52, 31), new(0, 31)],
                Fill = Rgb(0x322342), Opacity = .48
            });
            tile.Children.Add(new Polygon
            {
                Points = [new(0, 20), new(13, 16), new(35, 22), new(52, 12 + i % 3 * 4), new(52, 31), new(0, 31)],
                Fill = Rgb(0x19142f), Opacity = .55
            });
            var x = 9 + i % 4 * 58;
            var y = (compact ? 73 : 111) + i / 4 * 38;
            art.Place(tile, x, y);
            art.Box(x + 4, y + 21, 30, 2, Rgb(0xffffff), 1);
            if (i == 0) art.Box(x + 4, y + 26, 18, 1, Accent, 1);
        }
        return art.Screen(Rgb(0x17151e));
    }
}
