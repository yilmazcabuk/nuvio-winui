using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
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

    public static bool ShouldBlurThumbnail(LibraryEntry entry, Episode? episode, ProfileSettings settings)
    {
        if (!settings.BlurNextUp || !settings.UseEpisodeThumbnails ||
            settings.WatchStyle == ContinueWatchingStyle.Poster || episode == null || !HasEpisodeThumbnail(entry, episode))
            return false;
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
        return entries.Where(entry => Matches(entry, text)).ToArray();
    }

    // Keep the saved order and let thumbnail strips stop after their first few matches.
    public static IEnumerable<LibraryEntry> FilterSaved(IReadOnlyList<LibraryEntry> saved,
        string query, string? kind, string? genre)
    {
        var text = query.Trim();
        if (text.Length == 0 && kind == null && genre == null) return saved;
        return saved.Where(entry =>
            (kind == null || entry.Title.CatalogType() == kind) &&
            (genre == null || entry.Title.Genres.Contains(genre, StringComparer.OrdinalIgnoreCase)) &&
            (text.Length == 0 || Matches(entry, text)));
    }

    public static IEnumerable<LibraryEntry> SavedView(IReadOnlyList<LibraryEntry> entries, SavedLibraryView view)
    {
        var saved = Saved(entries, new ProfileSettings(Sort: view.Sort, Filter: view.Filter));
        return FilterYears(FilterSaved(saved, "", view.Kind, view.Genre), view.FromYear, view.ThroughYear);
    }

    public static IEnumerable<LibraryEntry> FilterYears(IEnumerable<LibraryEntry> entries, int? from, int? through)
    {
        if (from == null && through == null) return entries;
        // Series metadata can be a range. Match the premiere year, never unknown dates.
        return entries.Where(entry => entry.Title.ReleaseInfo?.TrimStart() is { Length: >= 4 } release &&
            int.TryParse(release.AsSpan(0, 4), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var year) &&
            year >= (from ?? 1000) && year <= (through ?? 9999));
    }

    /// <summary>Prefer exact titles across sources. Preserve library state when the same title is returned twice.</summary>
    public static IReadOnlyList<LibraryEntry> SearchCatalog(IReadOnlyList<LibraryEntry> entries, string query,
        IReadOnlyList<LibraryTitle> matches)
    {
        var text = query.Trim();
        if (text.Length == 0) return entries;
        var local = Search(entries, text);
        var result = new List<LibraryEntry>(local.Count + matches.Count);
        var seen = new HashSet<(string Type, string Id)>();
        foreach (var entry in local)
            if (entry.Title.CatalogKey() is not { } key || seen.Add(key)) result.Add(entry);

        foreach (var title in matches)
            if (title.CatalogKey() is { } key && seen.Add(key))
                result.Add(new(title, null, null) { InLibrary = false });

        // OrderBy is stable. Keep provider ranking and local precedence within each tier.
        return result.OrderBy(entry => entry.Title.Name.Equals(text, StringComparison.OrdinalIgnoreCase) ? 0
            : entry.Title.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 1 : 2).ToArray();
    }

    private static bool Matches(LibraryEntry entry, string text)
    {
        if (entry.Title.Name.Contains(text, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var genre in entry.Title.Genres)
            if (genre?.Contains(text, StringComparison.OrdinalIgnoreCase) == true) return true;
        return false;
    }
}
