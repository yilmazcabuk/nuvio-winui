using System.ComponentModel;
using Microsoft.UI.Xaml;
using Nuvio.Desktop.Artwork;
using Nuvio.Domain.Settings;

namespace Nuvio.Desktop.Home;

public enum PosterPlacement { Shelf, Grid, Thumbnail, Card, Strip }

/// <summary>Only realized pictures observe the active profile's display preferences.</summary>
public sealed partial class PosterImage : CoverImage
{
    public HomeShelfLayout LayoutSource { get; set; } = null!;
    public PosterPlacement Placement { get; set; }

    public PosterImage()
    {
        Loaded += (_, _) =>
        {
            LayoutSource.PropertyChanged += SettingsChanged;
            Refresh();
        };
        Unloaded += (_, _) => LayoutSource.PropertyChanged -= SettingsChanged;
        DataContextChanged += (_, _) => Refresh();
    }

    private void SettingsChanged(object? sender, PropertyChangedEventArgs args) => Refresh();

    private void Refresh()
    {
        if (LayoutSource == null) return;
        var card = DataContext as TitleCard;
        var custom = card == null ? null : LayoutSource.Model?.Personal.ArtworkFor(card.Entry);
        var landscape = Placement switch
        {
            PosterPlacement.Shelf => LayoutSource.Options.Style == PosterStyle.Landscape,
            PosterPlacement.Grid => LayoutSource.GridStyle == PosterStyle.Landscape,
            PosterPlacement.Card => true,
            _ => false
        };
        UserImage = landscape ? custom?.Backdrop ?? custom?.Poster : custom?.Poster;
        if (Placement is PosterPlacement.Shelf or PosterPlacement.Grid)
            Landscape = landscape ? card?.Backdrop : null;
    }
}
