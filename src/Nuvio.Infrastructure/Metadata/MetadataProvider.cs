using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Nuvio.Application.Details;
using Nuvio.Application.Streams;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Metadata;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Infrastructure.Metadata;

/// <summary>Optional read-only enrichment. Credentials are attached solely to fixed-host TMDB requests.</summary>
public sealed class MetadataProvider : IMetadataProvider
{
    private static readonly HttpClient Tmdb = new(new HttpClientHandler
    {
        UseCookies = false, UseDefaultCredentials = false, AllowAutoRedirect = false
    }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 2 * 1024 * 1024 };

    private readonly AddonStreamProvider addons;
    private readonly HttpClient client;
    private readonly string token;
    public string Locale { get; }

    public MetadataProvider(AddonStreamProvider addons) : this(addons, Tmdb,
        Environment.GetEnvironmentVariable("NUVIO_TMDB_READ_TOKEN") ?? "",
        Environment.GetEnvironmentVariable("NUVIO_TMDB_LANGUAGE") ?? CultureInfo.CurrentUICulture.Name) { }

    public MetadataProvider(AddonStreamProvider addons, HttpClient client, string token, string language)
    {
        this.addons = addons;
        this.client = client;
        this.token = token.Trim();
        if (this.token.Length is 0 or > 4096 || this.token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')))
        {
            Locale = "";
            return;
        }
        Locale = language.Length is 2 or 5 && language.Take(2).All(char.IsAsciiLetter)
            && (language.Length == 2 || language[2] == '-' && language.Skip(3).All(char.IsAsciiLetter))
            ? language : "en-US";
    }

    public async Task<TitleDetails?> FetchAsync(string manifest, LibraryTitle title, CancellationToken ct)
    {
        try { return await addons.MetadataAsync(manifest, title, ct).ConfigureAwait(false); }
        catch (StreamDiscoveryException) { return null; }
    }

    public async Task<TitleDetails?> TranslateAsync(TitleDetails details, CancellationToken ct)
    {
        if (Locale == "" || details.Title.CatalogType() is not { } type) return null;
        bool series = type == "series";
        var id = details.Title.ContentId;
        var tmdb = ExplicitId(id) ?? details.TmdbId;
        string? imdb = IsImdb(id) ? id : IsImdb(details.ImdbId) ? details.ImdbId : null;
        if (tmdb is not > 0)
        {
            if (imdb == null) return null;
            var matches = await GetAsync($"find/{imdb}?external_source=imdb_id", ct).ConfigureAwait(false);
            tmdb = TmdbResponse.Match(matches, series);
            if (tmdb == null) return null;
        }
        string resource = series ? "tv" : "movie";
        var json = await GetAsync($"{resource}/{tmdb}?language={Locale}&append_to_response=credits,external_ids,videos", ct)
            .ConfigureAwait(false);
        return TmdbResponse.Title(json, details.Title, tmdb.Value, imdb, series);
    }

    public async Task<EpisodeDetails[]?> TranslateSeasonAsync(int tmdbId, int season, CancellationToken ct)
    {
        if (Locale == "" || tmdbId <= 0 || season < 0) return null;
        var json = await GetAsync($"tv/{tmdbId}/season/{season}?language={Locale}", ct).ConfigureAwait(false);
        return TmdbResponse.Season(json, season);
    }

    public async Task<FilmographyCredit[]?> FilmographyAsync(int personId, CancellationToken ct)
    {
        if (Locale == "" || personId <= 0) return null;
        var json = await GetAsync($"person/{personId}/combined_credits?language={Locale}", ct).ConfigureAwait(false);
        return TmdbResponse.Filmography(json, personId);
    }

    public async Task<string?> ExternalImdbIdAsync(LibraryTitle title, CancellationToken ct)
    {
        if (Locale == "" || ExplicitId(title.ContentId) is not int id || title.CatalogType() is not { } type)
            return null;
        var resource = type == "series" ? "tv" : "movie";
        var json = await GetAsync($"{resource}/{id}/external_ids", ct).ConfigureAwait(false);
        var imdb = TmdbResponse.ExternalImdbId(json, id);
        return imdb is { Length: >= 9 and <= 12 } && IsImdb(imdb) ? imdb : null;
    }

    private static int? ExplicitId(string id) =>
        id.StartsWith("tmdb:", StringComparison.OrdinalIgnoreCase) && id.Skip(5).All(char.IsAsciiDigit) &&
        int.TryParse(id.AsSpan(5), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;

    private static bool IsImdb(string? value) => value is { Length: >= 3 and <= 16 } &&
        value.StartsWith("tt", StringComparison.Ordinal) && value.Skip(2).All(char.IsAsciiDigit);

    private async Task<JsonElement> GetAsync(string resource, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.themoviedb.org/3/{resource}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return default;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
            return document.RootElement.Clone();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return default; }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException) { return default; }
    }
}
