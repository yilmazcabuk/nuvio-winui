namespace Nuvio.Application.Library;

public static class LibraryQuery
{
    public static IReadOnlyList<LibraryEntry> ContinueWatching(IReadOnlyList<LibraryEntry> entries) =>
        entries.Where(entry => entry.CanResume)
            .OrderByDescending(entry => entry.Progress!.LastUpdatedEpochMs).ToArray();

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
