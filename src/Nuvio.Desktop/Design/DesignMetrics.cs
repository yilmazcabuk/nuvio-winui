using Microsoft.UI.Xaml;

namespace Nuvio.Desktop;

/// <summary>Use the same app resources for XAML, adaptive layouts and controls constructed in code.</summary>
internal static class DesignMetrics
{
    public static Style Style(string key) => (Style)App.Current.Resources[key];
    public static double Size(string key) => (double)App.Current.Resources[key];
    public static double MediaHeadingSize => Size("MediaHeadingSize");
    public static double FilmHeadingSize(double width) =>
        Math.Clamp(width * .055, Size("CompactFilmHeadingSize"), MediaHeadingSize);

    public static double PageGutter(double width) => width switch
    {
        >= 1440 => 48,
        >= 1200 => 32,
        >= 1024 => 28,
        >= 768 => 24,
        _ => 16
    };
}
