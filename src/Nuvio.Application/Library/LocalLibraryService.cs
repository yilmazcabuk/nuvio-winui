using Nuvio.Domain.Library;

namespace Nuvio.Application.Library;

public sealed class LocalLibraryService(ILocalLibraryStore store)
{
    public Task<IReadOnlyList<LocalVideo>> ListAsync(int profileId, CancellationToken ct = default) =>
        store.ReadAsync(profileId, ct);

    public Task<LocalVideo> AddAsync(int profileId, string path, CancellationToken ct = default)
    {
        var fullPath = NormalizePath(path);
        var title = Path.GetFileNameWithoutExtension(fullPath);
        if (!LocalVideo.Supports(Path.GetExtension(fullPath)) || string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Select a supported video file.", nameof(path));

        return store.AddIfMissingAsync(profileId, new LocalVideo(fullPath, title), ct);
    }

    public Task RemoveAsync(int profileId, string path, CancellationToken ct = default) =>
        store.RemoveReferenceAsync(profileId, NormalizePath(path), ct);

    // Path normalization must work while a removable drive is disconnected.
    private static string NormalizePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Expected a full file path.", nameof(path));
        return Path.GetFullPath(path);
    }
}
