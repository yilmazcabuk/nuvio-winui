using Microsoft.UI.Xaml.Media;
using Nuvio.Domain.Settings;
using global::Windows.UI;
using global::Windows.UI.ViewManagement;

namespace Nuvio.Desktop.Settings;

internal static class ProfileAppearance
{
    internal static AccessibilitySettings Contrast { get; } = new();

    public static void Reset() => Apply(new());

    public static Color Apply(ProfileSettings settings)
    {
        // Shared brush instances are also held by generated controls and template
        // parts. Update them in place so a live system theme switch reaches both.
        if (Contrast.HighContrast)
            return ApplyContrast(DesktopMotion.SystemSettings.UIElementColor);
        Set("PrimaryText", ColorOf(0xF5F7FB));
        Set("SecondaryText", ColorOf(0xBAC3D1));
        Set("MutedText", ColorOf(0xA0ABBC));
        Set("FieldSurface", Color.FromArgb(15, 255, 255, 255));
        Set("FineBorder", Color.FromArgb(37, 255, 255, 255));
        Set("ErrorText", ColorOf(0xFF9999));
        Set("ArtworkCaption", Color.FromArgb(191, 13, 13, 15));
        Set("PlayerInk", ColorOf(0xFFFFFF));
        Set("PlayerControlsSurface", Color.FromArgb(0, 0, 0, 0));
        Set("PlayerButtonSurface", Color.FromArgb(89, 0, 0, 0));
        Set("PlayerTrack", Color.FromArgb(77, 255, 255, 255));
        Set("PlayerSelection", ColorOf(0x26384F));
        Set("PlayerSelectionInk", ColorOf(0xFFFFFF));
        var theme = settings.ColorTheme;
        var palette = PaletteFor(theme);
        var background = ColorOf(settings.Amoled ? 0 : palette.Surface);
        var accent = ColorOf(palette.Accent);
        var foreground = ContrastInk(accent);
        Set("Surface", background);
        Set("ElevatedSurface", ColorOf(palette.Elevated));
        Set("PosterSurface", ColorOf(palette.Card));
        Set("Accent", accent);
        Set("AccentForeground", foreground);
        Set("Selection", accent);
        Set("SelectionForeground", foreground);
        return background;
    }

    internal static Color ApplyContrast(Func<UIElementType, Color> read)
    {
        var surface = read(UIElementType.Window);
        var ink = read(UIElementType.WindowText);
        var selected = read(UIElementType.Highlight);
        var onSelected = read(UIElementType.HighlightText);
        foreach (var name in new[] { "Surface", "ElevatedSurface", "PosterSurface", "FieldSurface" }) Set(name, surface);
        foreach (var name in new[] { "PrimaryText", "SecondaryText", "MutedText", "FineBorder", "ErrorText" }) Set(name, ink);
        Set("ArtworkCaption", surface);
        Set("PlayerInk", ink);
        Set("PlayerControlsSurface", surface);
        Set("PlayerButtonSurface", surface);
        Set("PlayerTrack", surface);
        Set("PlayerSelection", selected);
        Set("PlayerSelectionInk", onSelected);
        Set("Accent", selected);
        Set("Selection", selected);
        Set("AccentForeground", onSelected);
        Set("SelectionForeground", onSelected);
        return surface;
    }

    private static void Set(string name, Color color)
    {
        var brush = (SolidColorBrush)Microsoft.UI.Xaml.Application.Current.Resources[name];
        if (!brush.Color.Equals(color)) brush.Color = color;
    }

    public static Color Swatch(ProfileTheme theme) => ColorOf(PaletteFor(theme).Accent);

    private static Color ColorOf(int rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    // Compare both inks using linear sRGB. Profile accents are also used for selected badges.
    private static Color ContrastInk(Color background)
    {
        static double Linear(byte channel)
        {
            var c = channel / 255d;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        var luminance = 0.2126 * Linear(background.R) + 0.7152 * Linear(background.G) + 0.0722 * Linear(background.B);
        var white = 1.05 / (luminance + 0.05);
        var black = (luminance + 0.05) / 0.05;
        return ColorOf(white > black ? 0xFFFFFF : 0x000000);
    }

    private readonly record struct Palette(int Accent, int Surface, int Elevated, int Card);

    private static Palette PaletteFor(ProfileTheme theme) => theme switch
    {
        ProfileTheme.Crimson => new(0xFF6468, 0x110E11, 0x20191D, 0x302329),
        ProfileTheme.Ocean => new(0x53B5EF, 0x0B1015, 0x141E27, 0x1E2C38),
        ProfileTheme.Violet => new(0xC697FF, 0x100E16, 0x1D1928, 0x2B2439),
        ProfileTheme.Emerald => new(0x68C784, 0x0C120F, 0x16221B, 0x203027),
        ProfileTheme.Amber => new(0xFFA438, 0x120F0C, 0x221C15, 0x30291E),
        ProfileTheme.Rose => new(0xFF719F, 0x120D11, 0x22181F, 0x32222D),
        ProfileTheme.Gold => new(0xEBC05A, 0x12100B, 0x221D13, 0x30291C),
        ProfileTheme.Jade => new(0x46D8AA, 0x0A1211, 0x142220, 0x1C302D),
        ProfileTheme.RoseGold => new(0xEFAE9D, 0x130F10, 0x231B1C, 0x332629),
        ProfileTheme.ArcticBlue => new(0x80A8FF, 0x0C0F16, 0x171D2A, 0x202B3E),
        ProfileTheme.Graphite => new(0xB8C1CE, 0x0E1013, 0x1B1E23, 0x272C33),
        _ => new(0xF4F6FA, 0x0D0F14, 0x191D26, 0x252B37)
    };
}
