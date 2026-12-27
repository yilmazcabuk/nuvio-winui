using Nuvio.Domain.Library;

namespace Nuvio.Application.Library;

public sealed class LocalLibraryService(ILocalLibraryStore store)
{
    public Task<IReadOnlyList<LocalVideo>> ListAsync(int profileId, CancellationToken ct = default) =>
        store.ReadAsync(profileId, ct);

    public Task<LocalVideo> AddAsync(int profileId, string path, CancellationToken ct = default)
    {
        var (fullPath, title, extension) = store.DescribePath(path);
        if (!LocalVideo.Supports(extension) || string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Select a supported video file.", nameof(path));

        return store.AddIfMissingAsync(profileId, new LocalVideo(fullPath, title), ct);
    }

    public Task RemoveAsync(int profileId, string path, CancellationToken ct = default) =>
        store.RemoveReferenceAsync(profileId, store.DescribePath(path).FullPath, ct);
}
