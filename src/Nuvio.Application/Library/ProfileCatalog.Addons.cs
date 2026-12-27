using Nuvio.Application.Catalog;
using Nuvio.Application.Streams;

namespace Nuvio.Application.Library;

public sealed partial class ProfileCatalog
{
    private readonly SemaphoreSlim changes = new(1);

    public async Task InstallAsync(string address, CancellationToken ct = default, bool deferPages = false)
    {
        var manifest = streams.ValidateProvider(address);
        var snapshot = Installed;
        var existing = snapshot.FirstOrDefault(item => item.Manifest == manifest);
        if (existing == null && snapshot.Count >= 32)
            throw new StreamDiscoveryException("Remove an add-on before installing another.");
        SavedCatalog updated;
        if (deferPages)
        {
            // Only the manifest is required to reserve the new rows. Each page refreshes independently.
            var catalogs = await streams.DescribeAsync(manifest, ct).ConfigureAwait(false);
            updated = new SavedCatalog(manifest, existing?.Titles ?? [])
                { Catalogs = catalogs, Slices = existing?.Slices ?? [], Enabled = existing?.Enabled ?? true };
        }
        else
        {
            var (catalogs, titles) = await streams.SnapshotAsync(manifest, ct, existing?.Titles).ConfigureAwait(false);
            updated = new SavedCatalog(manifest, titles) { Catalogs = catalogs, Enabled = existing?.Enabled ?? true };
        }
        List<SavedCatalog> items = [.. snapshot];
        if (existing == null) items.Insert(0, updated);
        else items[items.IndexOf(existing)] = updated;
        await SaveAsync(items, ct, snapshot).ConfigureAwait(false);
    }

    public async Task CacheAsync(IReadOnlyList<SavedCatalog> expected, CatalogFeed feed, CancellationToken ct)
    {
        await changes.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Installed != expected || feed.Rows.Count == 0 || feed.Rows.Any(row => row.Request.Query.Length > 0) ||
                feed.Rows.All(row => row.Failed)) return;
            var groups = feed.Rows.Where(row => row.Request.Catalog.Id.Length != 0)
                .ToLookup(row => row.Request.Manifest);
            if (groups.Count == 0) return;
            var next = expected.Select(provider =>
            {
                var rows = groups[provider.Manifest];
                if (!rows.Any()) return provider;
                return new SavedCatalog(provider.Manifest, rows.SelectMany(r => r.FirstPage).ToArray())
                {
                    Catalogs = provider.Catalogs, Enabled = provider.Enabled,
                    Slices = rows.Select(r => new CatalogSlice(r.Request.Catalog.Type, r.Request.Catalog.Id, r.FirstPage.Count)).ToArray()
                };
            }).ToArray();
            var first = next[0];
            await store.ReplaceAsync(Copy(first, first.Manifest, first.Enabled, next[1..]), ct).ConfigureAwait(false);
            for (int i = 0; i < next.Length; i++) expected[i].Accept(next[i]);
        }
        finally { changes.Release(); }
    }

    public Task EditAsync(SavedCatalog item, int position, bool enabled, CancellationToken ct = default)
    {
        var snapshot = Installed;
        List<SavedCatalog> next = [.. snapshot];
        if (!next.Remove(item)) throw Changed();
        if (position >= 0) next.Insert(Math.Min(next.Count, position), Copy(item, item.Manifest, enabled));
        return SaveAsync(next, ct, snapshot);
    }

    private async Task SaveAsync(IReadOnlyList<SavedCatalog> next, CancellationToken ct,
        IReadOnlyList<SavedCatalog>? expected = null)
    {
        await changes.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (expected != null && !ReferenceEquals(Installed, expected)) throw Changed();
            var first = next.FirstOrDefault();
            var snapshot = first == null ? null : Copy(first, first.Manifest, first.Enabled, next.Skip(1).ToArray());
            await store.ReplaceAsync(snapshot, ct).ConfigureAwait(false);
            Installed = next;
        }
        finally { changes.Release(); }
    }

    private static SavedCatalog Copy(SavedCatalog item, string manifest, bool enabled,
        IReadOnlyList<SavedCatalog>? others = null) =>
        new(manifest, item.Titles) { Catalogs = item.Catalogs, Enabled = enabled, Others = others ?? [], Slices = item.Slices };

    private static StreamDiscoveryException Changed() => new("The add-on list changed. Try again.");
}
