using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Storage;

namespace Nuvio.Infrastructure.Playback;

/// <summary>The account document is the sole writer after first use. A pre-sync preview remains untouched.</summary>
public sealed class JsonHistoryStore : IHistoryStore
{
    private readonly string directory;
    private readonly JsonProfileFile<HistoryState> file;

    public JsonHistoryStore(string directory)
    {
        this.directory = Path.GetFullPath(directory);
        file = new(this.directory, "history", Validate, InitialAsync);
    }

    private async Task<IReadOnlyList<HistoryState>> InitialAsync(int slot, CancellationToken ct)
    {
        var previous = await new JsonPlaybackProgressStore(directory).ReadAsync(slot, ct).ConfigureAwait(false);
        return [HistoryState.FromLocal(previous)];
    }

    public async Task<HistoryState> ReadAsync(int slot, CancellationToken ct) =>
        (await file.ReadAsync(slot, ct).ConfigureAwait(false))[0];

    public Task<HistoryState> EditAsync(int slot, Func<HistoryState, HistoryState> change, CancellationToken ct) =>
        file.EditAsync(slot, documents => documents[0] = change(documents[0]), ct);

    public Task<IDisposable> AcquireSyncAsync(int slot, CancellationToken ct) =>
        Task.Run<IDisposable>(() =>
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, FormattableString.Invariant($"history-{slot}.sync"));
            return File.OpenHandle(path, FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.None, FileOptions.DeleteOnClose);
        }, ct);

    private static void Validate(IReadOnlyList<HistoryState> documents, int slot)
    {
        if (documents.Count != 1 || documents[0] is not { Rows: not null, Revision: >= 0 } state ||
            state.Cursors is { Progress: < 0 } or { Watched: < 0 })
            throw Invalid();
        JsonPlaybackProgressStore.Validate(state.Rows.Select(r => r?.Value!), slot);
        var progress = new HashSet<long>();
        var watched = new HashSet<long>();
        foreach (var row in state.Rows)
        {
            if (row.ProgressRevision < 0 || row.ProgressRevision > state.Revision ||
                row.WatchedRevision < 0 || row.WatchedRevision > state.Revision ||
                row.ProgressRevision != 0 && !progress.Add(row.ProgressRevision) ||
                row.WatchedRevision != 0 && !watched.Add(row.WatchedRevision) ||
                (row.ProgressRevision != 0 || row.WatchedRevision != 0) && !row.CanUpload())
                throw Invalid();
        }
    }

    private static InvalidDataException Invalid() => new("Invalid playback sync state for this profile.");
}
