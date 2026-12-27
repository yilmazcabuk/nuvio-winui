using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Library;

public sealed record CatalogSlice(string Type, string Id, int Count);

public sealed class SavedCatalog(string manifest, IReadOnlyList<LibraryTitle> titles)
{
    public string Manifest { get; } = manifest;
    private IReadOnlyList<CatalogSlice> slices = [];
    public IReadOnlyList<LibraryTitle> Titles { get; private set; } = titles;
    public IReadOnlyList<CatalogSlice> Slices { get => slices; init => slices = value; }

    internal IReadOnlyList<LibraryTitle> Seed(AddonCatalog row, bool first)
    {
        if (Slices.Count == 0)
            return first ? Titles.Where(t => t.CatalogType() == row.Type).ToArray() : [];
        int offset = 0;
        foreach (var slice in Slices)
        {
            if (slice.Type == row.Type && slice.Id == row.Id)
                return Titles.Skip(offset).Take(slice.Count).ToArray();
            offset += slice.Count;
        }
        return [];
    }

    internal void Accept(SavedCatalog snapshot)
    {
        Titles = snapshot.Titles;
        slices = snapshot.Slices;
    }
    public IReadOnlyList<AddonCatalog> Catalogs { get; init; } = [];
    public bool Enabled { get; init; } = true;
    public IReadOnlyList<SavedCatalog> Others { get; init; } = [];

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

/// <summary>Explicit provider choices, ordered within a profile. All changes commit in one protected file.</summary>
public sealed partial class ProfileCatalog(StreamDiscoveryService streams, IProfileCatalogStore store)
{
    public StreamDiscoveryService Streams => streams;
    public IReadOnlyList<SavedCatalog> Installed { get; private set; } = [];
    public SavedCatalog? Current => Installed.FirstOrDefault(addon => addon.Enabled);

    public async Task RestoreAsync(CancellationToken ct = default)
    {
        var saved = await store.ReadAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (saved == null) { Installed = []; return; }
        var list = saved.Others.Prepend(saved);
        Installed = list.Select(item => Copy(item, streams.ValidateProvider(item.Manifest), item.Enabled))
            .DistinctBy(item => item.Manifest, StringComparer.Ordinal).ToArray();
    }

    public async Task ConnectAsync(string address, CancellationToken ct = default)
    {
        var manifest = streams.ValidateProvider(address);
        // A new configuration, even on the same host, must never inherit the previous provider's results.
        var cached = Current is { } saved && saved.Manifest == manifest ? saved.Titles : null;
        var (catalogs, titles) = await streams.SnapshotAsync(manifest, ct, cached).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        // Stream-only add-ons legitimately have no catalogs. Retain the old provider until commit succeeds.
        await SaveAsync([new(manifest, titles) { Catalogs = catalogs }], ct).ConfigureAwait(false);
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await SaveAsync([], ct).ConfigureAwait(false);
    }

    public IReadOnlyList<LibraryTitle> Discover(IReadOnlyList<LibraryTitle> library)
    {
        if (Current == null) return [];
        // Preserve the user's own metadata and ordering for titles returned by both sources.
        var keys = new HashSet<(string Type, string Id)>();
        foreach (var item in library)
            if (item.CatalogKey() is { } key) keys.Add(key);
        return Installed.Where(addon => addon.Enabled).SelectMany(addon => addon.Titles)
            .Where(title => title.CatalogKey() is { } key && keys.Add(key)).ToArray();
    }
}
