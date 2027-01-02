namespace Nuvio.Domain.Settings;

public enum AccentSource { Theme, Windows, Custom }
public enum BackgroundStyle { Solid, Gradient, Acrylic, Mica }
public enum CornerStyle { Default, Sharp, Slight, Rounded, Pill }

/// <summary>RGB values have no alpha channel. Opacity settings use percentages.</summary>
public sealed record AppearanceCustomization
{
    public AccentSource Accent { get; init; }
    public int CustomAccent { get; init; } = 0x87D6F4;
    public bool DynamicAccent { get; init; } = true;
    public BackgroundStyle Background { get; init; }
    public CornerStyle Corners { get; init; }
    public int Scale { get; init; } = 100;
    public int? BaseColor { get; init; }
    public int? SurfaceColor { get; init; }
    public int? BorderColor { get; init; }
    public int NavigationOpacity { get; init; } = 64;
    public int MenuOpacity { get; init; } = 100;
    public int PlayerOpacity { get; init; } = 77;

    public bool IsValid() => Enum.IsDefined(Accent) && Enum.IsDefined(Background) && Enum.IsDefined(Corners) &&
        Scale is >= 80 and <= 150 && Scale % 5 == 0 &&
        CustomAccent is >= 0 and <= 0xFFFFFF && Color(BaseColor) && Color(SurfaceColor) && Color(BorderColor) &&
        NavigationOpacity is >= 20 and <= 100 && MenuOpacity is >= 50 and <= 100 && PlayerOpacity is >= 20 and <= 100;

    private static bool Color(int? color) => color is null or >= 0 and <= 0xFFFFFF;
}
