using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;

namespace Nuvio.Application.Library;

public sealed class LibrarySyncException(string message) : Exception(message);

/// <summary>Bound to one signed-in account. A successful push acknowledges the entire batch.</summary>
public interface ILibraryRemote
{
    Task<long> GetCursorAsync(int slot, CancellationToken ct);
    Task<LibrarySnapshot> SnapshotAsync(int slot, CancellationToken ct);
    Task<LibraryDeltaPage> DeltasAsync(int slot, long since, int limit, CancellationToken ct);
    Task PushAsync(int slot, IReadOnlyList<LibraryTitle> items, CancellationToken ct);
    Task DeleteAsync(int slot, string contentId, CancellationToken ct);
}
