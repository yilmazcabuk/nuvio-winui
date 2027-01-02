using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Nuvio.Domain.Settings;
using global::Windows.UI;
using global::Windows.UI.ViewManagement;

namespace Nuvio.Desktop.Settings;

internal static class ProfileAppearance
{
    internal static AccessibilitySettings Contrast { get; } = new();

    // Capture the XAML defaults once, before a profile or a contrast theme can change them.
    // Keep the brush instances alive for controls already on screen and realized templates.
    private static readonly Dictionary<UIElementType, string[]> ContrastRoles = new()
    {
        [UIElementType.Window] = ["Surface", "MenuSurface", "PlayerGlass", "ElevatedSurface", "PosterSurface", "FieldSurface",
            "SelectionTint", "ArtworkCaption", "BackdropScrim", "PlayerControlsSurface", "PlayerButtonSurface", "PlayerTrack",
            "CinematicSurface", "CinematicTint"],
        [UIElementType.WindowText] = ["PrimaryText", "SecondaryText", "MutedText", "FineBorder", "ErrorText",
            "PlayerInk", "ImdbRatingText", "TmdbRatingText", "DividerBrush", "CinematicStroke"],
        [UIElementType.Highlight] = ["Accent", "AccentPointerOver", "AccentPressed", "Selection", "PlayerSelection",
            "CinematicAccent", "CinematicEdge"],
        [UIElementType.HighlightText] = ["AccentForeground", "SelectionForeground", "PlayerSelectionInk", "CinematicInk"]
    };

    private static readonly Dictionary<string, Color> Defaults = ContrastRoles.Values
        .SelectMany(names => names).ToDictionary(name => name, name => Brush(name).Color);
    private static readonly AcrylicBrush GroupGlass = (AcrylicBrush)App.Current.Resources["SplitGlass"];
    private static readonly AcrylicBrush PlayerGlass = (AcrylicBrush)App.Current.Resources["PlayerGroupGlass"];
    private static readonly Color GlassFallback = GroupGlass.FallbackColor;

    internal static event Action<AppearanceCustomization>? Changed;
    private static bool dynamicAccent = true;
    private static int? artwork;
    private static Storyboard? accentFade;

    public static void Reset()
    {
        artwork = null;
        Apply(new());
    }

    internal static void SetArtworkAccent(int? rgb, bool transition = false)
    {
        if (artwork == rgb) return;
        artwork = rgb;
        if (!Contrast.HighContrast) ApplyArtworkAccent(transition && DesktopMotion.Enabled);
    }

    private static void ApplyArtworkAccent(bool animate = false)
    {
        // The backdrop tints are deliberately dark. Mix with white for the smaller controls,
        // retaining the sampled hue and a readable foreground even for deep blues.
        var accent = Brush("Accent").Color;
        if (dynamicAccent && artwork is { } rgb)
        {
            var tint = ColorOf(rgb);
            static byte Lift(byte value) => (byte)(130 + (value * 125 + 127) / 255);
            accent = Color.FromArgb(255, Lift(tint.R), Lift(tint.G), Lift(tint.B));
        }
        // Read the displayed color before interrupting a transition. A fast title change
        // can clear the old picture and complete the next decode a few frames later.
        var previous = Brush("CinematicAccent").Color;
        accentFade?.Stop();
        accentFade = null;
        Set("CinematicAccent", accent);
        Set("CinematicInk", ContrastInk(accent));
        Set("CinematicTint", Color.FromArgb(Defaults["CinematicTint"].A, accent.R, accent.G, accent.B));
        Set("CinematicEdge", Color.FromArgb(Defaults["CinematicEdge"].A, accent.R, accent.G, accent.B));
        if (!animate || previous.Equals(accent)) return;
        accentFade = new Storyboard { FillBehavior = FillBehavior.Stop };
        foreach (var key in new[] { "CinematicAccent", "CinematicTint", "CinematicEdge" })
        {
            var brush = Brush(key);
            var change = new ColorAnimation
            {
                From = Color.FromArgb(brush.Color.A, previous.R, previous.G, previous.B),
                To = brush.Color, Duration = TimeSpan.FromMilliseconds(DesktopMotion.Normal)
            };
            Storyboard.SetTarget(change, brush);
            Storyboard.SetTargetProperty(change, "Color");
            accentFade.Children.Add(change);
        }
        accentFade.Begin();
    }

    public static Color Apply(ProfileSettings settings)
    {
        currentScale = settings.Appearance.Scale;
        if (Contrast.HighContrast)
            return ApplyContrast(DesktopMotion.SystemSettings.UIElementColor);

        var options = settings.Appearance;
        var palette = Resolve(settings);
        dynamicAccent = options.DynamicAccent;
        ApplyGlass(GroupGlass, options.NavigationOpacity, 64);
        ApplyGlass(PlayerGlass, options.PlayerOpacity, 77);
        var background = palette.Surface;
        var foreground = ContrastInk(palette.Accent);
        foreach (var (name, normal) in Defaults)
        {
            if (name is "CinematicAccent" or "CinematicInk" or "CinematicTint" or "CinematicEdge") continue;
            Set(name, name switch
            {
                "Surface" => background,
                "ElevatedSurface" => palette.Elevated,
                "MenuSurface" => WithOpacity(palette.Elevated, options.MenuOpacity),
                "PlayerGlass" => options.PlayerOpacity == 77 ? normal : WithOpacity(normal, options.PlayerOpacity),
                "CinematicSurface" => options.NavigationOpacity == 64 ? normal : WithOpacity(normal, options.NavigationOpacity),
                "CinematicStroke" or "FineBorder" or "DividerBrush" when options.BorderColor is int line => ColorOf(line),
                "PosterSurface" => palette.Card,
                "SelectionTint" => Color.FromArgb(normal.A, palette.Accent.R, palette.Accent.G, palette.Accent.B),
                "Accent" or "AccentPointerOver" or "AccentPressed" or "Selection" => palette.Accent,
                "AccentForeground" or "SelectionForeground" => foreground,
                _ => normal
            });
        }
        ApplyArtworkAccent();
        ApplyChrome(settings.Amoled ? options with { Background = BackgroundStyle.Solid } : options);
        return background;
    }

    internal static Color ApplyContrast(Func<UIElementType, Color> read)
    {
        accentFade?.Stop();
        accentFade = null;
        PlayerGlass.FallbackColor = GroupGlass.FallbackColor = read(UIElementType.Window);
        PlayerGlass.AlwaysUseFallback = GroupGlass.AlwaysUseFallback = true;
        foreach (var (role, names) in ContrastRoles)
        {
            var color = read(role);
            foreach (var name in names) Set(name, color);
        }
        ApplyChrome(new() { Scale = currentScale });
        return Brush("Surface").Color;
    }

    private static int currentScale = 100;

    private static void ApplyChrome(AppearanceCustomization options)
    {
        ((ProfileChrome)App.Current.Resources["ProfileChrome"]).Update(options.Corners);
        Changed?.Invoke(options);
    }

    private static Color WithOpacity(Color value, int percent) =>
        Color.FromArgb((byte)Math.Round(percent * 2.55), value.R, value.G, value.B);

    private static void ApplyGlass(AcrylicBrush brush, int percent, int normal)
    {
        brush.AlwaysUseFallback = percent == 100;
        brush.TintOpacity = percent == normal ? .64 : percent / 100d;
        brush.TintLuminosityOpacity = percent == normal ? .78 : percent / 100d;
        brush.FallbackColor = percent == normal ? GlassFallback : WithOpacity(GlassFallback, percent);
    }

    internal static Palette Resolve(ProfileSettings settings)
    {
        var options = settings.Appearance;
        var theme = PaletteFor(settings.ColorTheme);
        var accent = options.Accent switch
        {
            AccentSource.Custom => ColorOf(options.CustomAccent),
            AccentSource.Windows => DesktopMotion.SystemSettings.GetColorValue(UIColorType.Accent),
            _ => theme.Accent
        };
        var background = settings.Amoled ? ColorOf(0) : options.BaseColor is int rgb ? DarkSurface(rgb) : theme.Surface;
        return new(accent, background, options.SurfaceColor is int panel ? DarkSurface(panel) : theme.Elevated,
            options.SurfaceColor is int tile ? DarkSurface(tile) : theme.Card);
    }

    // Keep light labels readable on user-selected surfaces, preserving the hue.
    // Accent and border colours can use the full colour range.
    private static Color DarkSurface(int rgb)
    {
        var color = ColorOf(rgb);
        while (Luminance(color) > .062)
            color = Color.FromArgb(255, (byte)(color.R * .94), (byte)(color.G * .94), (byte)(color.B * .94));
        return color;
    }

    private static SolidColorBrush Brush(string name) => (SolidColorBrush)App.Current.Resources[name];

    private static void Set(string name, Color color)
    {
        var brush = Brush(name);
        if (!brush.Color.Equals(color)) brush.Color = color;
    }

    public static Color Swatch(ProfileTheme theme) => PaletteFor(theme).Accent;

    internal static Color ColorOf(int rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static double Luminance(Color background)
    {
        static double Linear(byte channel)
        {
            var c = channel / 255d;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(background.R) + 0.7152 * Linear(background.G) + 0.0722 * Linear(background.B);
    }

    // Compare both inks using linear sRGB. Profile accents are also used for selected badges.
    internal static Color ContrastInk(Color background)
    {
        var luminance = Luminance(background);
        var white = 1.05 / (luminance + 0.05);
        var black = (luminance + 0.05) / 0.05;
        return ColorOf(white > black ? 0xFFFFFF : 0x000000);
    }

    internal readonly record struct Palette(Color Accent, Color Surface, Color Elevated, Color Card)
    {
        public Palette(int accent, int surface, int elevated, int card)
            : this(ColorOf(accent), ColorOf(surface), ColorOf(elevated), ColorOf(card)) { }
    }

    internal static Palette PaletteFor(ProfileTheme theme) => theme switch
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
        _ => new(Defaults["Accent"], Defaults["Surface"], Defaults["ElevatedSurface"], Defaults["PosterSurface"])
    };
}
