using System.Text.Json;
using Nuvio.Domain.Accounts;

namespace Nuvio.Infrastructure.Library;

public sealed record CachedCatalog(string Name, IReadOnlyList<LibraryTitle> Titles);

/// <summary>Reads a local add-on catalog with artwork stored beside its manifest.</summary>
public sealed class CachedCatalogReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    private readonly string directory;

    public CachedCatalogReader(string directory)
    {
        this.directory = Path.GetFullPath(directory);
        if (new Uri(this.directory).IsUnc)
            throw new ArgumentException("A local catalog directory is required.", nameof(directory));
    }

    public async Task<CachedCatalog> ReadAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await using var stream = File.OpenRead(LocalFile("films.json"));
        Catalog? catalog;
        try
        {
            catalog = await JsonSerializer.DeserializeAsync<Catalog>(stream, Json, ct).ConfigureAwait(false);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Could not read the cached catalog.", error);
        }
        if (catalog is null) throw new InvalidDataException("Missing cached catalog.");

        var titles = new List<LibraryTitle>(catalog.Metas.Length);
        foreach (var item in catalog.Metas)
        {
            ct.ThrowIfCancellationRequested();
            if (item is null || string.IsNullOrWhiteSpace(item.Id) ||
                string.IsNullOrWhiteSpace(item.Type) || string.IsNullOrWhiteSpace(item.Name))
                throw new InvalidDataException("Missing catalog title identity.");
            titles.Add(new LibraryTitle(item.Id, item.Type, item.Name)
            {
                Poster = Artwork(item.Poster),
                PosterShape = item.PosterShape ?? "POSTER",
                Background = Artwork(item.Background),
                Logo = Artwork(item.Logo),
                Status = item.Status,
                Description = item.Description,
                ReleaseInfo = item.ReleaseInfo,
                Runtime = item.Runtime,
                ImdbRating = item.ImdbRating,
                Genres = item.Genres ?? []
            });
        }
        return new(string.IsNullOrWhiteSpace(catalog.Name) ? "Catalog" : catalog.Name.Trim(), titles.AsReadOnly());
    }

    private string? Artwork(string? name)
    {
        if (name is null) return null;
        if (Path.GetExtension(name).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".webp"))
            throw new InvalidDataException("Unsupported artwork format.");
        return new Uri(LocalFile(name)).AbsoluteUri;
    }

    private string LocalFile(string name)
    {
        if (name.IndexOfAny(['/', '\\', ':']) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("The catalog requires local file names.");
        var file = new FileInfo(Path.Combine(directory, name));
        if (!file.Exists || file.LinkTarget is not null)
            throw new InvalidDataException("Missing or linked catalog file.");
        return file.FullName;
    }

    private sealed record Catalog(Meta[] Metas, string? Name = null);
    private sealed record Meta(
        string Id, string Type, string Name, string? Poster = null, string? PosterShape = null,
        string? Background = null, string? Description = null, string? ReleaseInfo = null,
        float? ImdbRating = null, string[]? Genres = null, string? Runtime = null,
        string? Logo = null, string? Status = null);
}
