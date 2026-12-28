using System.Numerics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Desktop.Settings;

namespace Nuvio.Desktop.Home;

public sealed partial class HomeView
{
    private static void ConfigurePosterPresenter(FrameworkElement host, bool posters)
    {
        // The native presenter spans the caption and gutter. Keep its focus and contrast visuals.
        var themes = host.Resources.ThemeDictionaries;
        if (!posters)
        {
            themes.Remove("Dark");
            return;
        }
        if (themes.ContainsKey("Dark")) return;
        var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        themes["Dark"] = new ResourceDictionary
        {
            ["GridViewItemPointerOverBorderBrush"] = clear,
            ["GridViewItemBackgroundPointerOver"] = clear,
            ["GridViewItemBackgroundPressed"] = clear,
            ["GridViewItemForegroundPointerOver"] = Brush("PrimaryText")
        };
    }

    private void EnterPoster(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Touch) SetPosterHover((FrameworkElement)sender, true);
    }

    private void LeavePoster(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Touch) SetPosterHover((FrameworkElement)sender, false);
    }

    private void RebindPoster(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (sender.IsLoaded) SetPosterHover(sender, false, reset: true);
    }

    private void ResetPoster(object sender, RoutedEventArgs args) => SetPosterHover((FrameworkElement)sender, false, reset: true);

    private static void SetPosterHover(FrameworkElement poster, bool over, bool reset = false)
    {
        if (poster.FindName("PosterArt") is not FrameworkElement art ||
            poster.FindName("PosterOutline") is not Border outline) return;
        var contrast = ProfileAppearance.Contrast.HighContrast;
        outline.Opacity = over && !contrast ? .6 : 0;
        if (reset || contrast || !DesktopMotion.Enabled)
        {
            art.ScaleTransition = null;
            art.Scale = Vector3.One;
            art.CenterPoint = Vector3.Zero;
            return;
        }

        // Only the picture moves inside the rounded tile. Keep the pointer target and badges fixed.
        art.ScaleTransition ??= new Vector3Transition { Duration = TimeSpan.FromMilliseconds(110) };
        art.CenterPoint = new(art.ActualSize / 2, 0);
        art.Scale = over ? new(1.025f, 1.025f, 1) : Vector3.One;
    }
}
