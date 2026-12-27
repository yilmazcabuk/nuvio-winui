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
        return entries.Where(entry =>
                entry.Title.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                entry.Title.Genres.Any(genre => genre?.Contains(text, StringComparison.OrdinalIgnoreCase) == true))
            .ToArray();
    }
}
