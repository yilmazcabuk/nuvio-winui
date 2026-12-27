using Nuvio.Domain.Accounts;

namespace Nuvio.Domain.Library;

// Native library_items has a single opaque content_id per profile. Content type is metadata.
// A pending key without a visible title is a tombstone. Never reuse a revision after acknowledgement.
public sealed record SavedLibraryState(
    long? Cursor,
    long Revision,
    IReadOnlyDictionary<string, LibraryTitle> Items,
    IReadOnlyDictionary<string, long> Pending)
{
    public static SavedLibraryState Empty => new(null, 0,
        new Dictionary<string, LibraryTitle>(StringComparer.Ordinal), new Dictionary<string, long>(StringComparer.Ordinal));

    public static bool ValidTitle(LibraryTitle? title) =>
        title is not null && !string.IsNullOrWhiteSpace(title.ContentId) &&
        !string.IsNullOrWhiteSpace(title.ContentType) && title.Name != null &&
        title.Genres != null && !title.Genres.Contains(null) && title.PosterShape != null;

    public SavedLibraryState Edit(string id, LibraryTitle? title, bool sync)
    {
        var items = new Dictionary<string, LibraryTitle>(Items, StringComparer.Ordinal);
        if (title == null) items.Remove(id);
        else items[id] = title;
        if (!sync) return this with { Items = items };

        var next = checked(Revision + 1);
        var pending = new Dictionary<string, long>(Pending, StringComparer.Ordinal) { [id] = next };
        return this with { Items = items, Pending = pending, Revision = next };
    }

    public SavedLibraryState Acknowledge(IEnumerable<KeyValuePair<string, long>> sent)
    {
        var pending = new Dictionary<string, long>(Pending, StringComparer.Ordinal);
        foreach (var (id, revision) in sent)
            if (pending.GetValueOrDefault(id) == revision) pending.Remove(id);
        return pending.Count == Pending.Count ? this : this with { Pending = pending };
    }

    public SavedLibraryState Replace(IReadOnlyList<LibraryTitle> snapshot, long beforeSnapshot)
    {
        var items = new Dictionary<string, LibraryTitle>(StringComparer.Ordinal);
        foreach (var title in snapshot) items[title.ContentId] = title;
        foreach (var id in Pending.Keys)
        {
            if (Items.TryGetValue(id, out var local)) items[id] = local;
            else items.Remove(id);
        }
        return this with { Items = items, Cursor = beforeSnapshot };
    }

    public SavedLibraryState Apply(IReadOnlyList<LibraryDelta> changes, long nextCursor)
    {
        var items = new Dictionary<string, LibraryTitle>(Items, StringComparer.Ordinal);
        foreach (var change in changes)
        {
            var id = change.Item.ContentId;
            if (Pending.ContainsKey(id)) continue;
            switch (change.Operation.Trim().ToLowerInvariant())
            {
                case "upsert": items[id] = change.Item; break;
                case "delete": items.Remove(id); break;
            }
        }
        // Even an ignored event was consumed, so the same page must not be requested forever.
        return this with { Items = items, Cursor = nextCursor };
    }
}
