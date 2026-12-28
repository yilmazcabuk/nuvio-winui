using Nuvio.Domain.Accounts;

namespace Nuvio.Domain.Streams;

public sealed record AddonManifest(IReadOnlyList<AddonCatalog> Catalogs, SubtitleCapabilities Subtitles);

public sealed record SubtitleResource(IReadOnlyList<string> Types, IReadOnlyList<string> IdPrefixes);

public sealed record SubtitleCapabilities(IReadOnlyList<SubtitleResource> Resources, bool SubtitleOnly = false)
{
    public static string? NormalizeType(string? type) => type.AsSpan().Trim().Equals("tv", StringComparison.OrdinalIgnoreCase)
        ? "series" : LibraryTitle.NormalizeCatalogType(type);

    public bool Matches(string type, string videoId)
    {
        if (NormalizeType(type) is not { } kind || string.IsNullOrWhiteSpace(videoId)) return false;
        // Type and prefix constraints must match the same resource, even for multi-resource providers.
        return Resources.Any(resource =>
            (resource.Types.Count == 0 || resource.Types.Any(value => NormalizeType(value) == kind)) &&
            (resource.IdPrefixes.Count == 0 || resource.IdPrefixes.Any(prefix => videoId.StartsWith(prefix, StringComparison.Ordinal))));
    }
}
