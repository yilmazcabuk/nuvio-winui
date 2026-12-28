using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Library;

public sealed record CatalogSlice(string Type, string Id, int Count);

internal readonly record struct CatalogMatch(LibraryTitle Primary, string? Backdrop = null, string? Poster = null,
    LibraryTitle? Supplement = null)
{
    // Keep provider order, but skip blank and repeated URLs so a later row can fill either slot.
    public CatalogMatch Include(LibraryTitle other) => this with
    {
        Backdrop = Backdrop ?? Alternative(other.Background),
        Poster = Poster ?? Alternative(other.Poster),
        Supplement = Supplement?.FillPreview(other) ?? other
    };

    private string? Alternative(string? url) => url?.Trim() is { Length: > 0 } value &&
        value != Primary.Background?.Trim() && value != Primary.Poster?.Trim() ? value : null;
}

public sealed class SavedCatalog(string manifest, IReadOnlyList<LibraryTitle> titles)
{
    public string Manifest { get; } = manifest;
    private IReadOnlyList<CatalogSlice> slices = [];
    private IReadOnlyList<AddonCatalog> catalogs = [];
    private bool manifestLoaded;
    public IReadOnlyList<LibraryTitle> Titles { get; private set; } = titles;
    public IReadOnlyList<CatalogSlice> Slices { get => slices; init => slices = value; }
    public IReadOnlyList<AddonCatalog> Catalogs { get => catalogs; init => catalogs = value; }
    // Older imports stored only the manifest address. A verified stream-only add-on also has zero rows.
    public bool ManifestLoaded { get => manifestLoaded || Catalogs.Count > 0; init => manifestLoaded = value; }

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
        catalogs = snapshot.Catalogs;
        manifestLoaded = snapshot.ManifestLoaded;
    }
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
        await SaveAsync([new(manifest, titles) { Catalogs = catalogs, ManifestLoaded = true }], ct).ConfigureAwait(false);
    }

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await SaveAsync([], ct).ConfigureAwait(false);
    }

    public IReadOnlyList<LibraryTitle> Discover(IReadOnlyList<LibraryTitle> library) => Discover(library, out _);

    internal IReadOnlyList<LibraryTitle> Discover(IReadOnlyList<LibraryTitle> library,
        out Dictionary<(string Type, string Id), CatalogMatch> matches)
    {
        matches = [];
        if (Current == null) return [];
        // Preserve the user's own metadata and ordering for titles returned by both sources.
        foreach (var item in library)
            if (item.CatalogKey() is { } key) matches.TryAdd(key, new(item));
        var discovered = new List<LibraryTitle>();
        foreach (var provider in Installed)
        {
            if (!provider.Enabled) continue;
            foreach (var title in provider.Titles)
            {
                if (title.CatalogKey() is not { } key) continue;
                if (matches.TryGetValue(key, out var existing)) matches[key] = existing.Include(title);
                else
                {
                    matches.Add(key, new(title));
                    discovered.Add(title);
                }
            }
        }
        return discovered;
    }
}
