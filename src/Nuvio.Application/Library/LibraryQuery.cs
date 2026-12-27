using Nuvio.Domain.Settings;

namespace Nuvio.Application.Library;

public static class LibraryQuery
{
    public static IReadOnlyList<LibraryEntry> Saved(IReadOnlyList<LibraryEntry> entries, ProfileSettings settings)
    {
        if (settings.Sort == LibrarySort.Default && settings.Filter == LibraryFilter.All &&
            entries.All(e => e.InLibrary)) return entries;

        var saved = entries.Where(entry => entry.InLibrary && settings.Filter switch
        {
            LibraryFilter.Watched => entry.WasWatched,
            LibraryFilter.Unwatched => !entry.WasWatched,
            _ => true
        });
        // LINQ caches the key once per entry. Keep provider order for equal prepared titles.
        var ordered = settings.Sort switch
        {
            LibrarySort.TitleAscending => saved.OrderBy(TitleKey, StringComparer.OrdinalIgnoreCase),
            LibrarySort.TitleDescending => saved.OrderByDescending(TitleKey, StringComparer.OrdinalIgnoreCase),
            LibrarySort.AddedAscending => ByDate(saved.OrderBy(entry => entry.Title.AddedAt)),
            LibrarySort.AddedDescending => ByDate(saved.OrderByDescending(entry => entry.Title.AddedAt)),
            _ => saved
        };
        return ordered.ToArray();
    }

    private static IOrderedEnumerable<LibraryEntry> ByDate(IOrderedEnumerable<LibraryEntry> ordered) =>
        ordered.ThenBy(TitleOrId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Title.ContentId, StringComparer.Ordinal);

    private static string TitleOrId(LibraryEntry entry) =>
        string.IsNullOrWhiteSpace(entry.Title.Name) ? entry.Title.ContentId : entry.Title.Name;

    private static string TitleKey(LibraryEntry entry)
    {
        var title = TitleOrId(entry).Trim();
        var length = 0;
        while (length < title.Length && !char.IsWhiteSpace(title[length])) length++;
        if (length == title.Length || length > 3) return title;
        var prefix = title.AsSpan(0, length);
        return prefix.Equals("the", StringComparison.OrdinalIgnoreCase) ||
               prefix.Equals("an", StringComparison.OrdinalIgnoreCase) ||
               prefix.Equals("a", StringComparison.OrdinalIgnoreCase)
            ? title.AsSpan(length).TrimStart().ToString() : title;
    }

    public static IReadOnlyList<LibraryEntry> ContinueWatching(IReadOnlyList<LibraryEntry> entries) =>
        entries.Where(entry => !entry.NextUpHidden && (entry.CanResume || entry.NextEpisode != null))
            .OrderByDescending(entry => entry.ContinueAt).ThenByDescending(entry => entry.CanResume).ToArray();

    // Only suggestions arrive incrementally. Keep existing resumes first when the timestamps tie.
    public static int NextUpPosition(IEnumerable<LibraryEntry> current, LibraryEntry suggestion)
    {
        if (suggestion.NextEpisode == null || suggestion.NextUpHidden) return -1;
        var index = 0;
        foreach (var item in current)
        {
            if (item.ContinueAt < suggestion.ContinueAt) break;
            index++;
        }
        return index;
    }

    public static IReadOnlyList<LibraryEntry> Search(IReadOnlyList<LibraryEntry> entries, string query)
    {
        var text = query.Trim();
        if (text.Length == 0) return entries;
        return entries.Where(entry => Matches(entry, text)).ToArray();
    }

    private static bool Matches(LibraryEntry entry, string text)
    {
        if (entry.Title.Name.Contains(text, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var genre in entry.Title.Genres)
            if (genre?.Contains(text, StringComparison.OrdinalIgnoreCase) == true) return true;
        return false;
    }
}
