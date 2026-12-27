using Nuvio.Application.Playback;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Library;

public sealed record LibraryEntry(LibraryTitle Title, LocalVideo? File, PlaybackProgress? Progress)
{
    public bool CanResume => Progress is { IsCompleted: false, HistoryOnly: false } && Progress.ResumePosition(0) > 0;
}

public sealed class BrowseLibrary(LocalLibraryService files, PlaybackProgressService progress, int profileId)
{
    public async Task<IReadOnlyList<LibraryEntry>> LoadAsync(
        IReadOnlyList<LibraryTitle> titles, CancellationToken ct = default)
    {
        var local = files.ListAsync(profileId, ct);
        var history = progress.ListAsync(profileId, ct);
        await Task.WhenAll(local, history).ConfigureAwait(false);
        return Project(await local, await history, titles);
    }

    public PlaybackRequest LocalPlayback(LocalVideo video) =>
        new(new PlaybackSession(profileId, video.Path, video.Path, video.Title), video.Path);

    public Task<LocalVideo> AddAsync(string selectedPath, CancellationToken ct = default) =>
        files.AddAsync(profileId, selectedPath, ct);

    public Task RemoveAsync(LocalVideo video, CancellationToken ct = default) =>
        files.RemoveAsync(profileId, video.Path, ct);

    public static IReadOnlyList<LibraryEntry> Project(IReadOnlyList<LocalVideo> files,
        IReadOnlyList<PlaybackProgress> history, IReadOnlyList<LibraryTitle> titles)
    {
        // A cloud ID and an unrelated local path may share display text. Never join them by title.
        var latest = new Dictionary<string, PlaybackProgress>(StringComparer.OrdinalIgnoreCase);
        var catalog = new Dictionary<(string Type, string Id), PlaybackProgress>();
        foreach (var item in history)
        {
            if (item.Session.IsCatalog)
            {
                var identity = (item.Session.SeasonNumber is null ? "movie" : "series", item.Session.ParentMetaId);
                if (!catalog.TryGetValue(identity, out var current) || current.LastUpdatedEpochMs < item.LastUpdatedEpochMs)
                    catalog[identity] = item;
                continue;
            }
            if (item.Session.VideoId != item.Session.ParentMetaId) continue;
            if (!latest.TryGetValue(item.Session.VideoId, out var existing) ||
                existing.LastUpdatedEpochMs < item.LastUpdatedEpochMs)
                latest[item.Session.VideoId] = item;
        }

        var result = new List<LibraryEntry>(files.Count + titles.Count);
        foreach (var video in files)
        {
            var title = new LibraryTitle(video.Path, "local", video.Title);
            result.Add(new LibraryEntry(title, video, latest.GetValueOrDefault(video.Path)));
        }

        foreach (var title in titles)
            result.Add(new LibraryEntry(title, null, catalog.GetValueOrDefault((title.ContentType, title.ContentId))));
        return result;
    }
}
