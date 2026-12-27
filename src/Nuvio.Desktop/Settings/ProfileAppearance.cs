using Microsoft.UI.Xaml.Media;
using Nuvio.Application.Accounts;
using Nuvio.Domain.Settings;
using global::Windows.UI;

namespace Nuvio.Desktop.Settings;

internal static class ProfileAppearance
{
    // Shared brushes update already-open controls too, including when a membership expires.
    public static void Reset() => Apply(new(), null);

    public static Color Apply(ProfileSettings settings, SessionMembership? membership)
    {
        var theme = ThemeAccess.Resolve(settings.ColorTheme, grant => membership?.Allows(grant) == true);
        var palette = PaletteFor(theme);
        var background = ColorOf(settings.Amoled ? 0 : palette.Surface);
        var accent = ColorOf(palette.Accent);
        var foreground = ColorOf(palette.LightText ? 0xFFFFFF : 0x111111);
        Set("Surface", background);
        Set("ElevatedSurface", ColorOf(palette.Elevated));
        Set("PosterSurface", ColorOf(palette.Card));
        Set("Accent", accent);
        Set("AccentForeground", foreground);
        Set("Selection", theme == ProfileTheme.White ? ColorOf(0xF5F7F8) : accent);
        Set("SelectionForeground", theme == ProfileTheme.White ? ColorOf(0x0D0D0F) : foreground);
        return background;
    }

    private static void Set(string name, Color color)
    {
        var brush = (SolidColorBrush)Microsoft.UI.Xaml.Application.Current.Resources[name];
        if (!brush.Color.Equals(color)) brush.Color = color;
    }

    public static Color Swatch(ProfileTheme theme) => ColorOf(PaletteFor(theme).Accent);

    private static Color ColorOf(int rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private readonly record struct Palette(int Accent, int Surface, int Elevated, int Card, bool LightText = false);

    private static Palette PaletteFor(ProfileTheme theme) => theme switch
    {
        ProfileTheme.Crimson => new(0xE53935, 0x0D0D0D, 0x1A1A1A, 0x241A1A, true),
        ProfileTheme.Ocean => new(0x1E88E5, 0x0D0D0F, 0x1A1A1E, 0x1A1F24, true),
        ProfileTheme.Violet => new(0x8E24AA, 0x0D0D0F, 0x1A1A1E, 0x1F1A24, true),
        ProfileTheme.Emerald => new(0x43A047, 0x0D0D0D, 0x1A1A1A, 0x1A241A, true),
        ProfileTheme.Amber => new(0xFB8C00, 0x0F0D0D, 0x1E1A1A, 0x24201A),
        ProfileTheme.Rose => new(0xD81B60, 0x0D0D0D, 0x1A1A1A, 0x241A1F, true),
        ProfileTheme.Gold => new(0xE8A91C, 0x0F0E0B, 0x1D1A14, 0x262116),
        ProfileTheme.Jade => new(0x22D37C, 0x0B0F0D, 0x141D18, 0x16251D),
        ProfileTheme.RoseGold => new(0xEC70A9, 0x100C0F, 0x1F161D, 0x281A24),
        ProfileTheme.ArcticBlue => new(0x3185F5, 0x0B0E14, 0x141A24, 0x161E2A, true),
        ProfileTheme.Graphite => new(0xAAB2BE, 0x0C0D0F, 0x17191D, 0x20242A),
        _ => new(0xF5F5F5, 0x0D0D0F, 0x151518, 0x202126)
    };
}
