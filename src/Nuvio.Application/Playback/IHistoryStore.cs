using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

public interface IHistoryStore
{
    Task<HistoryState> ReadAsync(int slot, CancellationToken ct);
    Task<HistoryState> EditAsync(int slot, Func<HistoryState, HistoryState> change, CancellationToken ct);
    Task<IDisposable> AcquireSyncAsync(int slot, CancellationToken ct);
}
