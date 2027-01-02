using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Nuvio.Desktop.Settings;
using Nuvio.Domain.Library;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

// The shared Home templates include catalog and folder rows with their own data contexts.
// Keep the shelf sizes local to this view so changing density never rebuilds the feed.
public sealed class HomeShelfLayout : ObservableObject
{
    private HomeLayout layout = HomeLayout.Balanced;
    private PosterStyle? gridStyle;
    internal HomeViewModel? Model { get; set; }
    internal LibraryCustomization Options { get; private set; } = new();
    internal PosterStyle GridStyle => gridStyle ?? Options.Style;

    internal void Apply(HomeLayout value, LibraryCustomization? options = null)
    {
        options ??= new();
        if (layout == value && Options == options) return;
        (layout, Options) = (value, options);
        OnPropertyChanged(string.Empty);
    }

    internal void SetGrid(SavedLibraryView? view) => SetProperty(ref gridStyle, view?.Style, string.Empty);
    internal void RefreshArtwork() => OnPropertyChanged(string.Empty);
    internal static double Aspect(PosterStyle style) => style switch
    {
        PosterStyle.Square => 1,
        PosterStyle.Landscape => 9d / 16,
        _ => 1.5
    };

    public Visibility Metadata => Show(GridStyle != PosterStyle.Minimal);
    public Visibility Caption => Show(Options.Style != PosterStyle.Minimal);
    public Visibility Ratings => Show(Options.ShowRatings);
    public Visibility Watched => Show(Options.ShowWatched);
    public Visibility Bars => Show(Options.Progress is PosterProgress.Thin or PosterProgress.Thick);
    public double Thickness => Options.Progress == PosterProgress.Thick ? 8 : 4;
    public double CheckpointThickness => Options.Progress == PosterProgress.Thick ? 7 : 3;
    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public double PosterWidth => Options.PosterWidth > 0 ? Options.PosterWidth :
        Options.Style == PosterStyle.Landscape ? CardWidth * .8 : layout switch
    {
        HomeLayout.Cinematic => 176,
        HomeLayout.Compact => 112,
        _ => 156
    };
    public double PosterHeight => Math.Round(PosterWidth * Aspect(Options.Style));
    public double RowHeight => PosterHeight + (Options.Style == PosterStyle.Minimal ? 30 : 60);
    public double CardWidth => layout == HomeLayout.Compact ? 272 : 346;
    public double CardHeight => Math.Round(CardWidth * 9 / 16);
}

public sealed partial class HomeView
{
    private void AttachPosterSettings()
    {
        var shelves = (HomeShelfLayout)Resources["ShelfLayout"];
        shelves.Model = model;
        model.PropertyChanged += (_, change) =>
        {
            if (string.IsNullOrEmpty(change.PropertyName) || change.PropertyName == nameof(model.Featured))
                ApplyFeaturedArtwork();
        };
        ApplyFeaturedArtwork();
    }

    private void ApplyFeaturedArtwork()
    {
        var art = model.Featured is { } featured ? model.Personal.ArtworkFor(featured.Entry) : null;
        HeroImage.UserImage = art?.Backdrop;
        TitleArtwork.UserImage = art?.Logo;
    }

    internal void RefreshUserArtwork()
    {
        ApplyFeaturedArtwork();
        ((HomeShelfLayout)Resources["ShelfLayout"]).RefreshArtwork();
    }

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

    private static void FitPosterFocus(UIElement sender, GettingFocusEventArgs args)
    {
        // The default focus target includes the caption and the gap to the next poster.
        // Let WinUI draw its indicator on the rounded artwork in poster templates.
        if (args.NewFocusedElement is GridViewItem { ContentTemplateRoot: FrameworkElement content } item &&
            VisualTreeHelper.GetChildrenCount(item) > 0 && VisualTreeHelper.GetChild(item, 0) is ListViewItemPresenter presenter)
            Control.SetIsTemplateFocusTarget(presenter, content.FindName("HoverTint") is null);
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
            poster.FindName("HoverTint") is not Border tint) return;
        var contrast = ProfileAppearance.Contrast.HighContrast;
        var effect = (tint.Tag as HomeShelfLayout)?.Options.Hover ?? PosterHover.Zoom;
        var animate = !reset && !contrast && DesktopMotion.Enabled && effect is PosterHover.Zoom or PosterHover.Lift;
        tint.Opacity = over && !animate && !contrast && effect != PosterHover.None
            ? effect == PosterHover.Highlight ? .18 : .08
            : 0;
        if (!animate)
        {
            art.TranslationTransition = null;
            art.Translation = Vector3.Zero;
            art.ScaleTransition = null;
            art.Scale = Vector3.One;
            art.CenterPoint = Vector3.Zero;
            return;
        }

        // Only the picture moves inside the rounded tile. Keep the pointer target and badges fixed.
        art.ScaleTransition ??= new Vector3Transition { Duration = TimeSpan.FromMilliseconds(110) };
        art.CenterPoint = new(art.ActualSize / 2, 0);
        var lift = effect == PosterHover.Lift;
        if (lift) art.TranslationTransition ??= new Vector3Transition { Duration = TimeSpan.FromMilliseconds(110) };
        art.Translation = over && lift ? new Vector3(0, -3, 0) : Vector3.Zero;
        var zoom = lift ? 1.07f : 1.025f;
        art.Scale = over ? new(zoom, zoom, 1) : Vector3.One;
    }
}
