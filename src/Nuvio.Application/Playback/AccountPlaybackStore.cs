using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

/// <summary>Publish the checkpoint and its pending operations together, even while a server request is in flight.</summary>
public sealed class AccountPlaybackStore(IHistoryStore history, TimeProvider clock) : IPlaybackProgressStore
{
    public async Task<IReadOnlyList<PlaybackProgress>> ReadAsync(int profileId, CancellationToken ct)
    {
        var state = await history.ReadAsync(profileId, ct).ConfigureAwait(false);
        return Values(state);
    }

    public async Task<PlaybackProgress> UpsertAsync(int profileId,
        Func<IReadOnlyList<PlaybackProgress>, PlaybackProgress> select, CancellationToken ct)
    {
        PlaybackProgress? written = null;
        await history.EditAsync(profileId, state =>
        {
            written = select(Values(state));
            if (written.Session.ProfileId != profileId) throw new InvalidDataException("Unexpected playback profile.");
            return Edit(state, written);
        }, ct).ConfigureAwait(false);
        return written!;
    }

    public async Task<PlaybackProgress?> UpdateAsync(PlaybackSession session,
        Func<PlaybackProgress, PlaybackProgress> change, CancellationToken ct)
    {
        PlaybackProgress? written = null;
        await history.EditAsync(session.ProfileId, state =>
        {
            var saved = session.FindProgress(Values(state));
            if (saved == null) return state;
            written = change(saved);
            if (written.Session != saved.Session || written.ProgressKey != saved.ProgressKey)
                throw new InvalidDataException("An edit cannot change the playback identity.");
            return Edit(state, written);
        }, ct).ConfigureAwait(false);
        return written;
    }

    public async Task<IReadOnlyList<PlaybackProgress>> UpsertManyAsync(int profileId,
        Func<IReadOnlyList<PlaybackProgress>, IReadOnlyList<PlaybackProgress>> select, CancellationToken ct)
    {
        IReadOnlyList<PlaybackProgress> written = [];
        await history.EditAsync(profileId, state =>
        {
            written = select(Values(state));
            foreach (var item in written)
            {
                if (item.Session.ProfileId != profileId) throw new InvalidDataException("Unexpected playback profile.");
                state = Edit(state, item);
            }
            return state;
        }, ct).ConfigureAwait(false);
        return written;
    }

    private HistoryState Edit(HistoryState state, PlaybackProgress value)
    {
        try { return state.Edit(value, clock.GetUtcNow().ToUnixTimeMilliseconds()); }
        catch (HistoryConflictException error) { throw new InvalidDataException(error.Message, error); }
    }

    private static PlaybackProgress[] Values(HistoryState state) => state.Rows.Select(row => row.Value).ToArray();
}
