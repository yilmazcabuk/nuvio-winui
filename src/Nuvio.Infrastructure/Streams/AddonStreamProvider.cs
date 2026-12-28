using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;
using Nuvio.Application.Catalog;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Infrastructure.Streams;

/// <summary>Reads one user-selected add-on. The provider never receives account credentials.</summary>
public sealed partial class AddonStreamProvider : IStreamProvider, ICatalogPages, IDisposable
{
    private const string ManifestSuffix = "/manifest.json";
    private readonly HttpClient client;

    public AddonStreamProvider() : this(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
    }) { }

    public AddonStreamProvider(HttpMessageHandler handler)
    {
        client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = 2 * 1024 * 1024
        };
    }

    public void Dispose() => client.Dispose();

    public string ValidateProvider(string url)
    {
        if (!TryAddress(url, out var address))
            throw new StreamDiscoveryException("Enter an HTTPS add-on address or a local HTTP address.");
        var path = address.GetLeftPart(UriPartial.Path).TrimEnd('/');
        if (!path.EndsWith(ManifestSuffix, StringComparison.Ordinal)) path += ManifestSuffix;
        return path + address.Query;
    }

    public static bool TryGetDirectUrl(string? url, [NotNullWhen(true)] out string? canonicalUrl)
    {
        canonicalUrl = null;
        if (url is null || url.Contains('|') || !TryAddress(url, out var address)) return false;
        if (Path.GetExtension(address.AbsolutePath).ToLowerInvariant() is ".torrent" or ".nzb" or ".html" or ".htm")
            return false;
        canonicalUrl = address.AbsoluteUri;
        return true;
    }

    private static bool TryAddress(string? value, [NotNullWhen(true)] out Uri? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(value) || value.Length > 8192 ||
            value.IndexOfAny(['#', '\\']) >= 0 || value.Any(char.IsControl)) return false;
        var url = value.Trim().Replace("|", "%7C");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host.Length == 0 ||
            !(uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback) ||
            !url.StartsWith(uri.Scheme + "://", StringComparison.OrdinalIgnoreCase)) return false;

        // An empty username before '@' is still a userinfo component.
        var authority = url.AsSpan(uri.Scheme.Length + 3);
        var end = authority.IndexOfAny('/', '?');
        if (authority[..(end < 0 ? authority.Length : end)].Contains('@')) return false;
        address = uri;
        return true;
    }

    public async Task<IReadOnlyList<AddonCatalog>> CatalogsAsync(string manifest, CancellationToken ct) =>
        (await ManifestAsync(manifest, false, ct).ConfigureAwait(false)).Catalogs;

    public async Task<IReadOnlyList<AddonCatalog>> DiscoverableCatalogsAsync(string manifest, CancellationToken ct) =>
        (await ManifestAsync(manifest, true, ct).ConfigureAwait(false)).Catalogs;

    public Task<AddonManifest> ManifestAsync(string manifest, bool allowSearch, CancellationToken ct) =>
        RequestAsync(ValidateProvider(manifest), json => AddonPayload.Manifest(json, allowSearch), ct);

    public Task<IReadOnlyList<LibraryTitle>> ReadCatalogAsync(
        string manifest, AddonCatalog catalog, CancellationToken ct) =>
        RequestAsync(Resource(manifest, "catalog", catalog.Type, catalog.Id),
            json => AddonPayload.Page(json, catalog.Type).Titles, ct);

    public Task<CatalogPage> ReadAsync(CatalogRequest request, CancellationToken ct)
    {
        var (manifest, catalog, offset, query) = request;
        if (offset < 0 || offset > 0 && !catalog.SupportsSkip || query.Length > 256 ||
            query.Length > 0 && !catalog.SupportsSearch || query.Any(char.IsControl))
            throw new StreamDiscoveryException("This catalog cannot load the requested page.");
        var extra = new List<string>(2);
        if (query.Length > 0) extra.Add("search=" + Uri.EscapeDataString(query));
        if (offset > 0) extra.Add($"skip={offset}");
        return RequestAsync(Resource(manifest, "catalog", catalog.Type, catalog.Id,
            extra.Count == 0 ? "" : "/" + string.Join('&', extra)), json => AddonPayload.Page(json, catalog.Type), ct);
    }

    public Task<IReadOnlyList<Episode>> EpisodesAsync(string manifest, string seriesId, CancellationToken ct) =>
        RequestAsync(Resource(manifest, "meta", "series", seriesId), AddonPayload.Episodes, ct);

    public Task<IReadOnlyList<StreamOption>> StreamsAsync(
        string manifest, string type, string videoId, CancellationToken ct) =>
        RequestAsync(Resource(manifest, "stream", type, videoId), AddonPayload.Streams, ct);

    private string Resource(string manifest, string resource, string type, string id, string extra = "")
    {
        if (type is not ("movie" or "series") || !AddonPayload.ValidId(id))
            throw new StreamDiscoveryException("The add-on needs a valid title identifier.");
        var address = new Uri(ValidateProvider(manifest));
        var prefix = address.GetLeftPart(UriPartial.Path)[..^ManifestSuffix.Length];
        return $"{prefix}/{resource}/{type}/{Uri.EscapeDataString(id)}{extra}.json{address.Query}";
    }

    // Only Popular and Featured, with an optional numeric page offset. Search terms stay on the original host.
    [GeneratedRegex(@"\A/catalog/(?:movie|series)/(?<id>top|imdbRating)(?:/skip=[0-9]+)?\.json\z")]
    private static partial Regex PublicCatalogPath();

    private static bool PublicCatalog(string url, Uri target)
    {
        const string origin = "https://v3-cinemeta.strem.io";
        if (!url.StartsWith(origin + "/", StringComparison.Ordinal)) return false;
        var path = url[origin.Length..];
        var match = PublicCatalogPath().Match(path);
        return match.Success && target.AbsoluteUri == $"https://cinemeta-catalogs.strem.io/{match.Groups["id"].Value}{path}";
    }

    private async Task<T> RequestAsync<T>(string url, Func<JsonElement, T> read, CancellationToken ct)
    {
        try
        {
            using var initial = await client.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct)
                .ConfigureAwait(false);
            // The public Cinemeta catalog moves to a fixed CDN. Never forward a private path,
            // query, credential or request for another provider across an origin boundary.
            using var follow = (int)initial.StatusCode is 301 or 302 or 307 or 308 &&
                initial.Headers.Location is { IsAbsoluteUri: true } target && PublicCatalog(url, target)
                ? await client.GetAsync(target, ct).ConfigureAwait(false) : null;
            var response = follow ?? initial;
            if (!response.IsSuccessStatusCode)
                throw new StreamDiscoveryException($"The add-on returned HTTP {(int)response.StatusCode}.", (int)response.StatusCode);
            var payload = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            using var json = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 32 });
            ct.ThrowIfCancellationRequested();
            return read(json.RootElement);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        catch (OperationCanceledException)
        {
            throw new StreamDiscoveryException("The add-on timed out.");
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException
            or UriFormatException or InvalidOperationException)
        {
            // HTTP and JSON exceptions may embed private configuration or media URLs.
            throw new StreamDiscoveryException("The add-on did not return a usable response.");
        }
    }
}
