using Nuvio.Application.Library;
using Nuvio.Domain.Party;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Party;

/// <summary>Only catalog coordinates cross the room boundary. The guest supplies all playable IDs and artwork.</summary>
public static class PartyCatalog
{
    public static LibraryEntry CatalogEntry(this PartyMedia media)
    {
        if (!media.HasCatalogIdentity()) throw new ArgumentException("Invalid catalog invitation.", nameof(media));
        var name = media.Title?.Trim() ?? "";
        if (media.Season is int season && media.Episode is int episode)
        {
            var suffix = FormattableString.Invariant($" · S{season:00}E{episode:00}");
            if (name.EndsWith(suffix, StringComparison.Ordinal)) name = name[..^suffix.Length];
        }
        if (name.Length is 0 or > 512 || name.Any(char.IsControl)) name = media.MetaId;
        return new(new(media.MetaId, media.MetaType, name), null, null) { InLibrary = false };
    }

    public static Episode? RequestedEpisode(this PartyMedia media) =>
        media.Season is int season && media.Episode is int episode ? new("", season, episode, "") : null;
}
