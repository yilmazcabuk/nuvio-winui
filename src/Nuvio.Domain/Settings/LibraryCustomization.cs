namespace Nuvio.Domain.Settings;

public enum PosterStyle { Portrait, Landscape, Square, Minimal }
public enum PosterHover { Zoom, Lift, Highlight, None }
public enum PosterProgress { Thin, Thick, Circle, Hidden }

/// <summary>A zero width follows the current layout. Explicit sizes apply to shelves and grids.</summary>
public sealed record LibraryCustomization(
    PosterStyle Style = PosterStyle.Portrait,
    int PosterWidth = 0,
    PosterHover Hover = PosterHover.Zoom,
    PosterProgress Progress = PosterProgress.Thin,
    bool ShowWatched = true,
    bool ShowRatings = true,
    bool ShowResolution = false,
    bool ShowNewEpisodes = false,
    bool ShowShelfBadges = false)
{
    public bool IsValid() => Enum.IsDefined(Style) && (PosterWidth == 0 || PosterWidth is >= 96 and <= 320) &&
        Enum.IsDefined(Hover) && Enum.IsDefined(Progress);
}
