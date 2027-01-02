using Nuvio.Domain.Settings;

namespace Nuvio.Domain.Library;

/// <summary>Rules are re-evaluated against the current library. No copied titles or search history.</summary>
public sealed record SavedLibraryView(Guid Id, string Name, LibrarySort Sort, LibraryFilter Filter,
    string? Kind, string? Genre, int? FromYear, int? ThroughYear, bool ListView,
    PosterStyle Style, int PosterWidth, bool PinToHome)
{
    public bool IsValid() => Id != Guid.Empty && Name.Length is > 0 and <= 60 &&
        Name.Trim() == Name && !Name.Any(char.IsControl) && Enum.IsDefined(Sort) && Enum.IsDefined(Filter) &&
        Kind is null or "movie" or "series" && (Genre == null || Genre.Length is > 0 and <= 128) &&
        (FromYear ?? 1000) >= 1000 && (ThroughYear ?? 9999) <= 9999 &&
        (FromYear ?? 1000) <= (ThroughYear ?? 9999) && new LibraryCustomization(Style, PosterWidth).IsValid();
}

public sealed record TitleArtworkChoice(string? Poster = null, string? Backdrop = null, string? Logo = null)
{
    internal bool IsValid() => new[] { Poster, Backdrop, Logo }.All(path => path == null ||
        path.Length is > 0 and <= 32767 && !path.Any(char.IsControl));
}

/// <summary>Per-PC data that must never enter a provider, synced profile or transferred preset.</summary>
public sealed record LibraryPersonalization(SavedLibraryView[] Views, Dictionary<string, TitleArtworkChoice> Artwork)
{
    public static LibraryPersonalization Empty => new([], []);

    public LibraryPersonalization Validate()
    {
        if (Views.Length > 64 || Views.Any(view => view == null || !view.IsValid()) ||
            Views.DistinctBy(view => view.Id).Count() != Views.Length ||
            Views.DistinctBy(view => view.Name, StringComparer.OrdinalIgnoreCase).Count() != Views.Length)
            throw new InvalidDataException("Use a unique name for each of up to 64 saved views.");
        if (Artwork.Any(item => item.Key.Length == 0 || item.Value == null || !item.Value.IsValid()))
            throw new InvalidDataException("Invalid artwork selection.");
        return this;
    }

    public LibraryPersonalization Save(SavedLibraryView view) => this with
    {
        Views = Views.Any(v => v.Id == view.Id)
            ? Views.Select(v => v.Id == view.Id ? view : v).ToArray()
            : [.. Views, view]
    };

    public LibraryPersonalization Delete(Guid id) => this with { Views = Views.Where(v => v.Id != id).ToArray() };

    public LibraryPersonalization WithArtwork(string key, TitleArtworkChoice choice)
    {
        var entries = new Dictionary<string, TitleArtworkChoice>(Artwork);
        if (choice == new TitleArtworkChoice()) entries.Remove(key);
        else entries[key] = choice;
        return this with { Artwork = entries };
    }
}
