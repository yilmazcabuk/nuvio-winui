using Nuvio.Domain.Library;

namespace Nuvio.Application.Library;

/// <summary>One account profile directory or an isolated guest directory.</summary>
public interface ISavedLibraryStore
{
    Task<SavedLibraryState> ReadAsync(int slot, CancellationToken ct);

    /// <summary>Apply a change to the latest durable state and publish it atomically.</summary>
    Task<SavedLibraryState> EditAsync(int slot, Func<SavedLibraryState, SavedLibraryState> change, CancellationToken ct);

    /// <summary>Exclude competing syncs on this cache without blocking offline edits.</summary>
    Task<IDisposable> AcquireSyncAsync(int slot, CancellationToken ct);
}
