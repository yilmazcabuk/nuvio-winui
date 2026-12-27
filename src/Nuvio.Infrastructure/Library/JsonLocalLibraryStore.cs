using Nuvio.Application.Library;
using Nuvio.Domain.Library;
using Nuvio.Infrastructure.Storage;

namespace Nuvio.Infrastructure.Library;

public sealed class JsonLocalLibraryStore(string previewDirectory) : ILocalLibraryStore
{
    private readonly JsonProfileFile<LocalVideo> file = new(previewDirectory, "library", Validate);

    // Resolve the name without probing the drive, which may be disconnected.
    public (string FullPath, string Title, string Extension) DescribePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Expected a full file path.", nameof(path));
        var fullPath = Path.GetFullPath(path);
        return (fullPath, Path.GetFileNameWithoutExtension(fullPath), Path.GetExtension(fullPath));
    }

    public Task<IReadOnlyList<LocalVideo>> ReadAsync(int profileId, CancellationToken ct) =>
        file.ReadAsync(profileId, ct);

    public Task<LocalVideo> AddIfMissingAsync(int profileId, LocalVideo video, CancellationToken ct) =>
        file.EditAsync(profileId, entries =>
        {
            var existing = entries.Find(item => item.Matches(video.Path));
            if (existing is not null) return existing;
            entries.Insert(0, video);
            return video;
        }, ct);

    public Task RemoveReferenceAsync(int profileId, string path, CancellationToken ct) =>
        file.EditAsync(profileId, entries => entries.RemoveAll(item => item.Matches(path)), ct);

    private static void Validate(IReadOnlyList<LocalVideo> entries, int profileId)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var video in entries)
        {
            if (video is null || string.IsNullOrWhiteSpace(video.Title) || !Path.IsPathFullyQualified(video.Path) ||
                !LocalVideo.Supports(Path.GetExtension(video.Path)) || !paths.Add(video.Path))
                throw new InvalidDataException($"Invalid video reference in profile {profileId}.");
        }
    }
}
