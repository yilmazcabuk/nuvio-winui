using Nuvio.Domain.Library;

namespace Nuvio.Windows.Artwork;

/// <summary>Handles public poster requests separately from authenticated account traffic.</summary>
public static class CoverSource
{
    private const int MaxBytes = 12 * 1024 * 1024;
    private static readonly HttpClient Pictures = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false
    })
    {
        MaxResponseContentBufferSize = MaxBytes,
        Timeout = TimeSpan.FromSeconds(12)
    };
    private static volatile string? _catalogDirectory;

    /// <summary>Trust only local images immediately beside the selected catalog manifest.</summary>
    public static void AllowCatalogDirectory(string? directory)
    {
        _catalogDirectory = directory == null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    }

    public static bool IsLocalVideo(string source) =>
        IsDrivePath(source) && LocalVideo.Supports(Path.GetExtension(source));

    // Called only for a local file picker result or the protected, profile-local artwork book.
    // This does not widen the URI policy for images supplied by a catalog or network provider.
    public static Task<Stream?> OpenUserImageAsync(string path, CancellationToken ct) => Task.Run<Stream?>(() =>
    {
        if (!IsDrivePath(path)) return null;
        var file = new FileInfo(path);
        if (file.Extension.ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".webp") ||
            !file.Exists || file.LinkTarget != null || file.Length is <= 0 or > MaxBytes) return null;
        return file.OpenRead();
    }, ct);

    private static bool IsDrivePath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' &&
        path[2] is '\\' or '/' && !path.AsSpan(2).Contains(':');

    /// <summary>Only the chosen native profile server can supply its public built-in images.</summary>
    public static async Task<Stream?> OpenBuiltInAsync(string server, string source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(server, UriKind.Absolute, out var origin) || origin.Host.Length == 0 ||
            origin.UserInfo.Length != 0 || server.Contains('@') || server.Contains('\\') ||
            !(origin.Scheme == Uri.UriSchemeHttps ||
              origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback &&
              (origin.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 || origin.Host == "localhost")) ||
            server != origin.GetLeftPart(UriPartial.Path).TrimEnd('/')) return null;

        // Match the literal path before Uri normalizes it. Never authorize another base path, port or bucket.
        var prefix = server + "/v1/storage/";
        if (!source.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var asset = source[prefix.Length..];
        var version = asset.IndexOf("?v=", StringComparison.Ordinal);
        if (version >= 0)
        {
            var digits = asset[(version + 3)..];
            if (digits.Length is < 1 or > 10 || !digits.All(char.IsAsciiDigit)) return null;
            asset = asset[..version];
        }
        if (!BuiltInNames.Any(name => asset == $"avatars/sky/{name}.png" ||
            asset == $"membership-profile-backgrounds/sky/{name}.jpg")) return null;

        using var response = await Pictures.GetAsync(source, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        var data = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        return new MemoryStream(data, writable: false);
    }

    private static readonly string[] BuiltInNames = ["ember", "lagoon", "orchid", "glacier", "eclipse"];

    public static bool IsPublicImageRedirect(Uri source, Uri target) =>
        source.IsAbsoluteUri && target.IsAbsoluteUri &&
        (MetahubArtwork.IsLiveMirror(source, target) || IsTmdbRedirect(source, target));

    private static bool IsTmdbRedirect(Uri source, Uri target) =>
        source.GetLeftPart(UriPartial.Authority) is "https://episodes.metahub.space" or
            "https://images.metahub.space" && source.Query.Length == 0 && source.Fragment.Length == 0 &&
        target.GetLeftPart(UriPartial.Authority) == "https://image.tmdb.org" &&
        target.AbsolutePath.StartsWith("/t/p/", StringComparison.Ordinal) &&
        target.Query.Length == 0 && target.Fragment.Length == 0;

    /// <summary>Returns a seekable image stream. The caller owns the returned stream.</summary>
    public static async Task<Stream?> OpenPictureAsync(string source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            uri.Fragment.Length != 0 || source.Contains('\\')) return null;

        if (uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length != 0 && !uri.IsLoopback)
        {
            using var response = await Pictures.GetAsync(uri, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return new MemoryStream(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), false);
            if ((int)response.StatusCode is not (301 or 302 or 307 or 308) ||
                response.Headers.Location is not { IsAbsoluteUri: true } target ||
                !IsPublicImageRedirect(uri, target)) return null;
            return new MemoryStream(await Pictures.GetByteArrayAsync(target, ct).ConfigureAwait(false), false);
        }

        var root = _catalogDirectory;
        if (root == null || !uri.IsFile || uri.IsUnc || uri.Host.Length != 0 || uri.Query.Length != 0 ||
            !source.StartsWith("file:///", StringComparison.OrdinalIgnoreCase) || !IsDrivePath(uri.LocalPath))
            return null;

        var file = new FileInfo(uri.LocalPath);
        if (!root.Equals(file.DirectoryName, StringComparison.OrdinalIgnoreCase) ||
            file.Extension.ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".webp"))
            return null;

        // Metadata and file opening can block on cloud-backed folders, even for a local drive.
        return await Task.Run<Stream?>(() =>
        {
            if (!file.Exists || file.LinkTarget != null || file.Length is <= 0 or > MaxBytes) return null;
            return file.OpenRead();
        }, ct).ConfigureAwait(false);
    }
}
