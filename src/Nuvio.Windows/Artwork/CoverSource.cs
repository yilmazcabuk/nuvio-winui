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

    private static bool IsDrivePath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' &&
        path[2] is '\\' or '/' && !path.AsSpan(2).Contains(':');

    /// <summary>Returns a seekable image stream. The caller owns the returned stream.</summary>
    public static async Task<Stream?> OpenPictureAsync(string source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            uri.Fragment.Length != 0 || source.Contains('\\')) return null;

        if (uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length != 0 && !uri.IsLoopback)
        {
            var data = await Pictures.GetByteArrayAsync(uri, ct).ConfigureAwait(false);
            return new MemoryStream(data, writable: false);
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
