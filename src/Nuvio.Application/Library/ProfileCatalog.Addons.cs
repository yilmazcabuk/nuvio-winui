using Nuvio.Application.Streams;

namespace Nuvio.Application.Library;

public sealed partial class ProfileCatalog
{
    private readonly SemaphoreSlim changes = new(1);

    public async Task InstallAsync(string address, CancellationToken ct = default)
    {
        var manifest = streams.ValidateProvider(address);
        var snapshot = Installed;
        var existing = snapshot.FirstOrDefault(item => item.Manifest == manifest);
        if (existing == null && snapshot.Count >= 32)
            throw new StreamDiscoveryException("Remove an add-on before installing another.");
        var (catalogs, titles) = await streams.SnapshotAsync(manifest, ct, existing?.Titles).ConfigureAwait(false);
        var updated = new SavedCatalog(manifest, titles) { Catalogs = catalogs };
        List<SavedCatalog> items = [.. snapshot];
        if (existing == null) items.Insert(0, updated);
        else items[items.IndexOf(existing)] = updated;
        await SaveAsync(items, ct, snapshot).ConfigureAwait(false);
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
        new(manifest, item.Titles) { Catalogs = item.Catalogs, Enabled = enabled, Others = others ?? [] };

    private static StreamDiscoveryException Changed() => new("The add-on list changed. Try again.");
}
