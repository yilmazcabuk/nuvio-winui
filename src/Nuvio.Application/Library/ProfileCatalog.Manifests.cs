using Nuvio.Application.Streams;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Library;

public sealed partial class ProfileCatalog
{
    /// <summary>Recover catalog capabilities for locally installed add-ons without probing synced suggestions.
    /// A slow or offline provider must not keep a ready provider out of search.</summary>
    public async Task LoadMissingManifestsAsync(Action<SavedCatalog> ready, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var expected = Installed;
        using var slots = new SemaphoreSlim(6);
        await Task.WhenAll(expected.Where(item => item.Enabled && !item.ManifestLoaded).Select(LoadAsync));

        async Task LoadAsync(SavedCatalog item)
        {
            await slots.WaitAsync(ct);
            IReadOnlyList<AddonCatalog> catalogs;
            try
            {
                if (Installed != expected) return;
                catalogs = await streams.DescribeAsync(item.Manifest, ct);
            }
            catch (StreamDiscoveryException) { return; } // Keep the offline cache and retry on the next restore.
            finally { slots.Release(); }

            await changes.WaitAsync(ct);
            try
            {
                if (Installed != expected || item.ManifestLoaded) return;
                var updated = new SavedCatalog(item.Manifest, item.Titles)
                {
                    Catalogs = catalogs, ManifestLoaded = true, Slices = item.Slices
                };
                var next = expected.Select(p => p == item ? updated : p).ToArray();
                await store.ReplaceAsync(Copy(next[0], next[0].Manifest, next[0].Enabled, next[1..]), ct);
                // Preserve installed provider identities for active stream requests and open editors.
                item.Accept(updated);
            }
            finally { changes.Release(); }
            if (!ct.IsCancellationRequested && Installed == expected) ready(item);
        }
    }
}
