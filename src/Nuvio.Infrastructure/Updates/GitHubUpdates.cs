using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Nuvio.Application.Updates;
using Nuvio.Domain.Updates;

namespace Nuvio.Infrastructure.Updates;

/// <summary>Public releases only. Feed metadata never selects a host, a local path or a process command.</summary>
public sealed class GitHubUpdates : IUpdateFeed, IDisposable
{
    private const int FeedLimit = 4 * 1024 * 1024;
    private readonly string directory;
    private readonly string repository;
    private readonly HttpClient client;

    private sealed record Asset(string Name, string State, string BrowserDownloadUrl, long Size, string? Digest = null);
    private sealed record Release(string TagName, bool Draft, bool Prerelease, Asset[] Assets,
        string? Name = null, string? Body = null);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, AllowDuplicateProperties = false
    };

    public GitHubUpdates(string directory, string repository = "yilmazcabuk/nuvio-winui", HttpMessageHandler? handler = null)
    {
        if (!Regex.IsMatch(repository, @"\A[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9][a-zA-Z0-9_.-]{0,99}\z"))
            throw new ArgumentException("Expected a release owner and repository name.", nameof(repository));
        this.directory = Path.GetFullPath(directory);
        this.repository = repository;
        client = new HttpClient(handler ?? new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
        });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Nuvio-WinUI");
    }

    public async Task<IReadOnlyList<UpdateRelease>> ReleasesAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var url = $"https://api.github.com/repos/{repository}/releases?per_page=100";
            using var response = await GetAsync(url, false, timeout.Token).ConfigureAwait(false);
            await response.Content.LoadIntoBufferAsync(FeedLimit, timeout.Token).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            var releases = JsonSerializer.Deserialize<Release[]>(bytes, Json);
            if (releases == null || releases.Length > 100 || releases.Any(r => r == null || r.Assets.Contains(null)))
                throw new JsonException();
            return releases.Select(r => new UpdateRelease(r.TagName, r.Name, r.Body, r.Draft, r.Prerelease,
                r.Assets.Where(a => a.State == "uploaded" && a.BrowserDownloadUrl == AssetUrl(r.TagName, a.Name))
                    .Select(a => new ReleaseAsset(a.Name, a.Size, Digest(a))).ToArray())).ToArray();
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            throw new UpdateException(UpdateFailure.Feed, "Could not read the Windows release feed.");
        }
    }

    private static string? Digest(Asset asset) => asset.Digest switch
    {
        null => null,
        { } text when text.StartsWith("sha256:", StringComparison.Ordinal) => text[7..],
        _ => throw new JsonException()
    };

    public async Task<IUpdatePackage> DownloadVerifiedAsync(DesktopUpdate update, IProgress<double>? progress,
        CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        try
        {
            // Refuse missing or conflicting hashes before fetching a potentially large installer.
            var expected = await ExpectedHashAsync(update, timeout.Token).ConfigureAwait(false);
            using var response = await GetAsync(AssetUrl(update.Tag, update.AssetName), true, timeout.Token)
                .ConfigureAwait(false);
            if (response.Content.Headers.ContentLength is { } length && length != update.SizeBytes)
                throw new UpdateException(UpdateFailure.Download, "The Windows installer size differs from its release.");
            await using var body = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            return await StagedUpdate.CreateAsync(directory, update, expected, body, progress, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException
            or CryptographicException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            throw new UpdateException(UpdateFailure.Download, "Could not download or verify the Windows installer.");
        }
    }

    private string AssetUrl(string tag, string name) => $"https://github.com/{repository}/releases/download/{tag}/{name}";

    private async Task<string> ExpectedHashAsync(DesktopUpdate update, CancellationToken ct)
    {
        using var response = await GetAsync(AssetUrl(update.Tag, DesktopUpdate.ManifestName), true, ct)
            .ConfigureAwait(false);
        await response.Content.LoadIntoBufferAsync(DesktopUpdate.MaxManifestBytes, ct).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (bytes.Length != update.Manifest.SizeBytes || update.Manifest.Sha256 is { } digest &&
            !digest.Equals(Convert.ToHexString(SHA256.HashData(bytes)), StringComparison.OrdinalIgnoreCase))
            throw new UpdateException(UpdateFailure.Checksum, "The checksum file differs from its release.");

        string? hash = null;
        foreach (var line in Encoding.UTF8.GetString(bytes).EnumerateLines())
        {
            if (line.IsEmpty || line[0] == '#') continue;
            if (line.Length <= 66 || line[64] != ' ' || line[65] is not (' ' or '*') ||
                line[..64].ContainsAnyExcept("0123456789abcdefABCDEF")) throw InvalidChecksum();
            var name = line[66..];
            if (!name.Equals(update.AssetName, StringComparison.OrdinalIgnoreCase)) continue;
            if (hash != null || !name.Equals(update.AssetName, StringComparison.Ordinal)) throw InvalidChecksum();
            hash = line[..64].ToString();
        }
        if (hash == null || update.Package.Sha256 is { } sha && !hash.Equals(sha, StringComparison.OrdinalIgnoreCase))
            throw InvalidChecksum();
        return hash;
    }

    private static UpdateException InvalidChecksum() =>
        new(UpdateFailure.Checksum, "The Windows installer checksum is missing or invalid.");

    private async Task<HttpResponseMessage> GetAsync(string url, bool asset, CancellationToken ct)
    {
        for (var redirects = 0; ; redirects++)
        {
            var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if (!asset && response.StatusCode == HttpStatusCode.NotFound)
                    throw new UpdateException(UpdateFailure.Feed, "The Windows release feed is private or unavailable.");
                if (!asset || redirects >= 3 || response.StatusCode is not (HttpStatusCode.MovedPermanently or
                    HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or
                    HttpStatusCode.PermanentRedirect) || response.Headers.Location is not
                    { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo: "", Fragment: "",
                      Host: "release-assets.githubusercontent.com" or "objects.githubusercontent.com" } location)
                    throw new HttpRequestException();
                url = location.AbsoluteUri;
            }
        }
    }

    public void Dispose() => client.Dispose();
}
