namespace Nuvio.Windows.Artwork;

/// <summary>Ordered display candidates for a wide surface. Saved metadata stays unchanged.</summary>
public sealed record LandscapeArtwork(string? Background, string? Poster, string? CatalogBackdrop = null,
    string? CatalogPoster = null, string? Thumbnail = null)
{
    public string? TitleLogo => MetahubArtwork.TitleLogo(Background) ?? MetahubArtwork.TitleLogo(Poster) ??
        MetahubArtwork.TitleLogo(CatalogBackdrop) ?? MetahubArtwork.TitleLogo(CatalogPoster);

    public IEnumerable<string> Candidates(int decodeWidth)
    {
        var large = decodeWidth > 1280;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in Sources())
            if (!string.IsNullOrWhiteSpace(source) && seen.Add(source))
                yield return source;

        IEnumerable<string?> Sources()
        {
            yield return Thumbnail;
            if (large) yield return MetahubArtwork.Backdrop(Background, true);
            yield return Background;
            yield return CatalogBackdrop;
            yield return MetahubArtwork.Backdrop(Poster, large);
            yield return MetahubArtwork.Backdrop(CatalogPoster, large);
            yield return Poster;
            yield return CatalogPoster;
        }
    }
}
