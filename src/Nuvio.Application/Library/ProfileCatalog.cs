using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Library;

public sealed class SavedCatalog(string manifest, IReadOnlyList<LibraryTitle> titles)
{
    public string Manifest { get; } = manifest;
    public IReadOnlyList<LibraryTitle> Titles { get; } = titles;

    // The native saved-library format omits original language. Look up a single title only
    // when opening a player, without replacing user metadata or copying the whole library.
    public string? OriginalLanguageFor(LibraryTitle title)
    {
        if (title.OriginalLanguage != null || title.CatalogKey() is not { } key) return title.OriginalLanguage;
        return Titles.FirstOrDefault(item => item.CatalogKey() == key)?.OriginalLanguage;
    }
}

public interface IProfileCatalogStore
{
    Task<SavedCatalog?> ReadAsync(CancellationToken ct);
    Task ReplaceAsync(SavedCatalog? catalog, CancellationToken ct);
}

/// <summary>One profile's explicit provider choice, including its last usable offline catalog.</summary>
public sealed class ProfileCatalog(StreamDiscoveryService streams, IProfileCatalogStore store)
{
    public StreamDiscoveryService Streams => streams;
    public SavedCatalog? Current { get; private set; }

    public async Task RestoreAsync(CancellationToken ct = default)
    {
        var saved = await store.ReadAsync(ct).ConfigureAwait(false);
        if (saved is not null) streams.ValidateProvider(saved.Manifest);
        ct.ThrowIfCancellationRequested();
        Current = saved;
    }

    public async Task ConnectAsync(string address, CancellationToken ct = default)
    {
        var manifest = streams.ValidateProvider(address);
        // A new configuration, even on the same host, must never inherit the previous provider's results.
        var cached = Current is { } saved && saved.Manifest == manifest ? saved.Titles : null;
        var titles = await streams.CatalogAsync(manifest, ct, cached).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        // Stream-only add-ons legitimately have no catalogs. Retain the old provider until commit succeeds.
        var updated = new SavedCatalog(manifest, titles);
        await store.ReplaceAsync(updated, ct).ConfigureAwait(false);
        Current = updated;
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await store.ReplaceAsync(null, ct).ConfigureAwait(false);
        Current = null;
    }

    public IReadOnlyList<LibraryTitle> Discover(IReadOnlyList<LibraryTitle> library)
    {
        if (Current is not { Titles.Count: > 0 } catalog) return [];
        // Preserve the user's own metadata and ordering for titles returned by both sources.
        var keys = new HashSet<(string Type, string Id)>();
        foreach (var item in library)
            if (item.CatalogKey() is { } key) keys.Add(key);
        return catalog.Titles.Where(title => title.CatalogKey() is { } key && keys.Add(key)).ToArray();
    }
}
