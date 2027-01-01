using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Desktop.Artwork;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

// The shared Home templates include catalog and folder rows with their own data contexts.
// Keep the shelf sizes local to this view so changing density never rebuilds the feed.
public sealed class HomeShelfLayout : ObservableObject
{
    private HomeLayout layout = HomeLayout.Balanced;

    internal void Apply(HomeLayout value) => SetProperty(ref layout, value, string.Empty);

    public double PosterWidth => layout switch
    {
        HomeLayout.Cinematic => 176,
        HomeLayout.Compact => 112,
        _ => 156
    };
    public double PosterHeight => PosterWidth * 1.5;
    public double RowHeight => PosterHeight + 60;
    public double CardWidth => layout == HomeLayout.Compact ? 272 : 346;
    public double CardHeight => Math.Round(CardWidth * 9 / 16);
}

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

    private void FitPosterFocus(UIElement sender, GettingFocusEventArgs args)
    {
        // The default focus target includes the caption and the gap to the next poster.
        // Let WinUI draw its indicator on the rounded artwork in poster templates.
        if (args.NewFocusedElement is GridViewItem { ContentTemplateRoot: FrameworkElement content } item &&
            VisualTreeHelper.GetChildrenCount(item) > 0 && VisualTreeHelper.GetChild(item, 0) is ListViewItemPresenter presenter)
        {
            Control.SetIsTemplateFocusTarget(presenter, content.FindName("HoverTint") is null);
            HighlightPoster(content);
        }
        else if (active == HomeTab) ShelfGlow.Follow(null);
    }

    private void EnterPoster(object sender, PointerRoutedEventArgs args)
    {
        HighlightPoster((FrameworkElement)sender);
        if (args.Pointer.PointerDeviceType != PointerDeviceType.Touch) SetPosterHover((FrameworkElement)sender, true);
    }

    private void HighlightPoster(FrameworkElement poster)
    {
        if (!covered && poster.FindName("PosterArt") is CoverImage image)
            (active == HomeTab ? ShelfGlow : BrowseGlow).Follow(image);
    }

    private void LeavePoster(object sender, PointerRoutedEventArgs args)
    {
        if (active == HomeTab) ShelfGlow.Follow(null);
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
            poster.FindName("HoverTint") is not Border tint) return;
        var contrast = ProfileAppearance.Contrast.HighContrast;
        var animate = !reset && !contrast && DesktopMotion.Enabled;
        tint.Opacity = over && !animate && !contrast ? .08 : 0;
        if (!animate)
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
