using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;
using Nuvio.Infrastructure.Storage;

namespace Nuvio.Infrastructure.Playback;

public sealed class JsonPlaybackProgressStore(string previewDirectory) : IPlaybackProgressStore
{
    private readonly JsonProfileFile<PlaybackProgress> file = new(previewDirectory, "playback", Validate);

    public Task<IReadOnlyList<PlaybackProgress>> ReadAsync(int profileId, CancellationToken cancellationToken) =>
        file.ReadAsync(profileId, cancellationToken);

    public Task<PlaybackProgress?> UpdateAsync(
        PlaybackSession session, Func<PlaybackProgress, PlaybackProgress> change, CancellationToken ct) =>
        file.EditAsync<PlaybackProgress?>(session.ProfileId, entries =>
        {
            var saved = session.FindProgress(entries);
            if (saved == null) return null;
            var update = change(saved);
            if (update.Session != saved.Session || update.ProgressKey != saved.ProgressKey)
                throw new InvalidDataException("An edit cannot change the playback identity.");
            entries[entries.IndexOf(saved)] = update;
            return update;
        }, ct);

    public Task<PlaybackProgress> UpsertAsync(
        int profileId, Func<IReadOnlyList<PlaybackProgress>, PlaybackProgress> select,
        CancellationToken cancellationToken) =>
        file.EditAsync(profileId, entries => Put(entries, select(entries)), cancellationToken);

    public Task<IReadOnlyList<PlaybackProgress>> UpsertManyAsync(int profileId,
        Func<IReadOnlyList<PlaybackProgress>, IReadOnlyList<PlaybackProgress>> select, CancellationToken ct) =>
        file.EditAsync(profileId, entries =>
        {
            var updates = select(entries);
            foreach (var item in updates) Put(entries, item);
            return updates;
        }, ct);

    private static PlaybackProgress Put(List<PlaybackProgress> entries, PlaybackProgress update)
    {
        var index = entries.FindIndex(entry => entry.Session.IsCatalog == update.Session.IsCatalog &&
            entry.ProgressKey == update.ProgressKey);
        if (index < 0) entries.Add(update);
        else if (entries[index].Session.IsSameItem(update.Session)) entries[index] = update;
        else throw new InvalidDataException("Playback key belongs to another title or episode.");
        return update;
    }

    internal static void Validate(IEnumerable<PlaybackProgress> entries, int profileId)
    {
        var keys = new HashSet<(bool Catalog, string Key)>();
        foreach (var entry in entries)
        {
            if (entry?.Session?.ProfileId != profileId || string.IsNullOrWhiteSpace(entry.ProgressKey) ||
                string.IsNullOrWhiteSpace(entry.Session.ParentMetaId) || string.IsNullOrWhiteSpace(entry.Session.VideoId))
                throw new InvalidDataException("Invalid playback identity for this profile.");
            if (entry.Watched is { PlayCount: < 1 } || entry.ClearedWatch is { PlayCount: < 1 } ||
                entry.ClearedWatch != null && (entry.Watched != null || entry.IsCompleted) ||
                entry.ManualCompletion && (!entry.IsCompleted || entry.Watched == null))
                throw new InvalidDataException("Invalid watched history for this profile.");
            if (!keys.Add((entry.Session.IsCatalog, entry.ProgressKey))) throw new InvalidDataException("Duplicate playback key.");
        }
    }
}
