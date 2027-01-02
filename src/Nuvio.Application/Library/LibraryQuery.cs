using System.Globalization;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Library;

public static class LibraryQuery
{
    public static IReadOnlyList<LibraryEntry> Saved(IReadOnlyList<LibraryEntry> entries, ProfileSettings settings)
    {
        var saved = entries.Where(entry => entry.InLibrary && settings.Filter switch
        {
            LibraryFilter.Watched => entry.WasWatched,
            LibraryFilter.Unwatched => !entry.WasWatched,
            _ => true
        });
        // The local library defaults to newest first. Files and fixture-only shelves have
        // no saved dates. Leave those in source order unless the user requests a sort.
        if (settings.Sort == LibrarySort.Default && InDefaultOrder(entries))
            return settings.Filter == LibraryFilter.All && entries.All(e => e.InLibrary) ? entries : saved.ToArray();

        // Prepare each key once. The ID tie-break is ascending even in descending sorts.
        var ordered = settings.Sort switch
        {
            LibrarySort.TitleAscending => saved.OrderBy(TitleKey, StringComparer.Ordinal),
            LibrarySort.TitleDescending => saved.OrderByDescending(TitleKey, StringComparer.Ordinal),
            LibrarySort.AddedAscending => saved.OrderBy(entry => entry.Title.AddedAt)
                .ThenBy(TitleOrId, StringComparer.Ordinal),
            _ => saved.OrderByDescending(entry => entry.Title.AddedAt)
                .ThenBy(TitleOrId, StringComparer.Ordinal)
        };
        return ordered.ThenBy(entry => entry.Title.ContentId, StringComparer.Ordinal).ToArray();
    }

    private static bool InDefaultOrder(IReadOnlyList<LibraryEntry> entries)
    {
        // SavedLibraryService already supplies descending dates. Only ties need a second key.
        long? previous = null;
        var undated = true;
        var descending = true;
        foreach (var entry in entries)
        {
            if (!entry.InLibrary) continue;
            var date = entry.Title.AddedAt;
            undated &= date == 0;
            descending &= previous == null || previous > date;
            if (!undated && !descending) return false;
            previous = date;
        }
        return true;
    }

    private static string TitleOrId(LibraryEntry entry)
    {
        var title = string.IsNullOrWhiteSpace(entry.Title.Name) ? entry.Title.ContentId : entry.Title.Name;
        // Kotlin lowercase() expands capital dotted I. .NET invariant casing leaves it unchanged.
        return title.ToLowerInvariant().Replace("İ", "i\u0307", StringComparison.Ordinal);
    }

    private static string TitleKey(LibraryEntry entry)
    {
        // The JVM article pattern uses ASCII whitespace, unlike the outer Unicode trim.
        const string separators = " \t\r\n\f\v";
        var name = TitleOrId(entry);
        var title = name.AsSpan().Trim();
        var length = title.IndexOfAny(separators);
        if (length is >= 1 and <= 3 && title[..length] is "the" or "an" or "a")
            title = title[length..].TrimStart(separators);
        return title.Length == name.Length ? name : title.ToString();
    }

    // After filtering, every entry without a suggestion has a valid resume point.
    // Break activity ties in its favor without recalculating playback positions.
    public static IReadOnlyList<LibraryEntry> ContinueWatching(IReadOnlyList<LibraryEntry> entries) =>
        entries.Where(entry => !entry.NextUpHidden && (entry.NextEpisode != null || entry.CanResume))
            .OrderByDescending(entry => entry.ContinueAt).ThenBy(entry => entry.NextEpisode != null).ToArray();

    public static bool SeparateUpcoming(LibraryEntry entry, ContinueWatchingOrder order) =>
        order == ContinueWatchingOrder.SplitUpcoming && entry.IsUpcoming;

    internal static bool HasEpisodeThumbnail(LibraryEntry entry, Episode episode) =>
        episode.Thumbnail?.Trim() is { Length: > 0 } url &&
        url != entry.Title.Poster?.Trim() && url != entry.Title.Background?.Trim() &&
        url != entry.CatalogPoster?.Trim() && url != entry.CatalogBackdrop?.Trim();

    public static string? ContinuationThumbnail(LibraryEntry entry, Episode? episode, ProfileSettings settings)
    {
        // Wide has a portrait strip beside the episode text. Keep the poster when metadata arrives.
        if (!settings.UseEpisodeThumbnails || settings.WatchStyle == ContinueWatchingStyle.Poster ||
            settings.WatchStyle == ContinueWatchingStyle.Wide && entry.Poster != null) return null;
        return episode != null && HasEpisodeThumbnail(entry, episode) ? episode.Thumbnail : null;
    }

    public static bool ShouldBlurThumbnail(LibraryEntry entry, Episode? episode, ProfileSettings settings)
    {
        if (!settings.BlurNextUp || episode == null || ContinuationThumbnail(entry, episode, settings) == null) return false;
        return entry.ProgressFor(episode) is not ({ IsCompleted: true } or { Watched: not null });
    }

    public static bool OpenContinuationDetails(LibraryEntry entry, ContinueWatchingAction action) =>
        action == ContinueWatchingAction.Details ||
        action == ContinueWatchingAction.DetailsForUpcoming && entry.IsUpcoming;

    // Suggestions arrive out of order. Keep resumes first for equal timestamps, then order future
    // releases by premiere in either the streaming tail or the separate Upcoming shelf.
    public static int NextUpPosition(IEnumerable<LibraryEntry> current, LibraryEntry suggestion,
        ContinueWatchingOrder order = ContinueWatchingOrder.Default)
    {
        if (suggestion.NextEpisode == null || suggestion.NextUpHidden) return -1;
        var index = 0;
        foreach (var item in current)
        {
            if (Precedes(suggestion, item, order)) break;
            index++;
        }
        return index;
    }

    private static bool Precedes(LibraryEntry next, LibraryEntry item, ContinueWatchingOrder order)
    {
        if (order != ContinueWatchingOrder.Default)
        {
            if (next.IsUpcoming != item.IsUpcoming) return item.IsUpcoming;
            if (next.IsUpcoming && next.NextEpisode!.Released != item.NextEpisode!.Released)
                return next.NextEpisode.Released < item.NextEpisode.Released;
        }
        return next.ContinueAt > item.ContinueAt;
    }

    public static IReadOnlyList<LibraryEntry> Search(IReadOnlyList<LibraryEntry> entries, string query)
    {
        var text = query.Trim();
        if (text.Length == 0) return entries;
        var compare = CultureInfo.CurrentUICulture.CompareInfo;
        return entries.Where(entry => Matches(entry, text, compare)).ToArray();
    }

    private const CompareOptions DisplayOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
    public static StringComparer GenreComparer => StringComparer.Create(CultureInfo.CurrentUICulture, DisplayOptions);

    // Keep the saved order and let thumbnail strips stop after their first few matches.
    public static IEnumerable<LibraryEntry> FilterSaved(IReadOnlyList<LibraryEntry> saved,
        string query, string? kind, string? genre)
    {
        var text = query.Trim();
        if (text.Length == 0 && kind == null && genre == null) return saved;
        var compare = CultureInfo.CurrentUICulture.CompareInfo;
        var genres = genre == null ? null : GenreComparer;
        return saved.Where(entry =>
            (kind == null || entry.Title.CatalogType() == kind) &&
            (genre == null || entry.Title.Genres.Contains(genre, genres)) &&
            (text.Length == 0 || Matches(entry, text, compare)));
    }

    /// <summary>Prefer exact titles across sources. Preserve library state when the same title is returned twice.</summary>
    public static IReadOnlyList<LibraryEntry> SearchCatalog(IReadOnlyList<LibraryEntry> entries, string query,
        IReadOnlyList<LibraryTitle> matches)
    {
        var text = query.Trim();
        if (text.Length == 0) return entries;
        var local = Search(entries, text);
        var compare = CultureInfo.CurrentUICulture.CompareInfo;
        // Rank the matching name (possibly a provider alias) before resolving the card
        // to its authoritative entry. Stable sorting preserves source order within a tier.
        var ranked = local.Concat(ProviderEntries(matches)).OrderBy(entry =>
            compare.Compare(entry.Title.Name, text, DisplayOptions) == 0 ? 0 :
            compare.IsPrefix(entry.Title.Name, text, DisplayOptions) ? 1 : 2);
        return ResolveCatalogHits(entries, ranked).ToArray();
    }

    public static IEnumerable<LibraryEntry> CatalogPage(IReadOnlyList<LibraryEntry> entries,
        IEnumerable<LibraryTitle> titles) => ResolveCatalogHits(entries, ProviderEntries(titles));

    private static IEnumerable<LibraryEntry> ProviderEntries(IEnumerable<LibraryTitle> titles) =>
        titles.Where(title => title.CatalogKey() != null).Select(title => new LibraryEntry(title, null, null) { InLibrary = false });

    private static IEnumerable<LibraryEntry> ResolveCatalogHits(IReadOnlyList<LibraryEntry> entries,
        IEnumerable<LibraryEntry> hits)
    {
        var seen = new HashSet<(string Type, string Id)>();
        Dictionary<(string Type, string Id), LibraryEntry>? state = null;
        foreach (var hit in hits)
        {
            if (hit.Title.CatalogKey() is not { } key)
            {
                yield return hit;
                continue;
            }
            if (!seen.Add(key)) continue;
            // Saved titles precede discovered, tracked and folder entries, just as in Details.
            // Skip building an index for searches that only return saved titles.
            if (!hit.InLibrary && state == null)
            {
                state = [];
                foreach (var entry in entries)
                    if ((entry.InLibrary || entry.Progress != null) && entry.Title.CatalogKey() is { } identity)
                        state.TryAdd(identity, entry);
            }
            yield return state?.GetValueOrDefault(key) ?? hit;
        }
    }

    private static bool Matches(LibraryEntry entry, string text, CompareInfo compare)
    {
        if (compare.IndexOf(entry.Title.Name, text, DisplayOptions) >= 0) return true;
        foreach (var genre in entry.Title.Genres)
            if (genre != null && compare.IndexOf(genre, text, DisplayOptions) >= 0) return true;
        return false;
    }
}
