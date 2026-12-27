using Nuvio.Domain.Library;

namespace Nuvio.Application.Library;

public interface ILocalLibraryStore
{
    (string FullPath, string Title, string Extension) DescribePath(string path);
    Task<IReadOnlyList<LocalVideo>> ReadAsync(int profileId, CancellationToken ct);
    Task<LocalVideo> AddIfMissingAsync(int profileId, LocalVideo video, CancellationToken ct);
    Task RemoveReferenceAsync(int profileId, string path, CancellationToken ct);
}
