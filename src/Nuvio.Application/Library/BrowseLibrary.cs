using Nuvio.Application.Playback;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Library;

public sealed record LibraryEntry(LibraryTitle Title, LocalVideo? File, PlaybackProgress? Progress)
{
    public bool InLibrary { get; init; } = true;
    public bool CanResume => Progress is { IsCompleted: false, HistoryOnly: false } && Progress.ResumePosition(0) > 0;
}

public sealed class BrowseLibrary(LocalLibraryService files, PlaybackProgressService progress, int profileId)
{
    public async Task<IReadOnlyList<LibraryEntry>> LoadAsync(
        IReadOnlyList<LibraryTitle> titles, CancellationToken ct = default,
        IReadOnlyList<LibraryTitle>? discovered = null)
    {
        var local = files.ListAsync(profileId, ct);
        var history = progress.ListAsync(profileId, ct);
        await Task.WhenAll(local, history).ConfigureAwait(false);
        return Project(await local, await history, titles, discovered);
    }

    public PlaybackRequest LocalPlayback(LocalVideo video) =>
        new(new PlaybackSession(profileId, video.Path, video.Path, video.Title), video.Path);

    public PlaybackRequest CatalogPlayback(LibraryTitle title, StreamOption source, Episode? episode)
    {
        if ((title.CatalogType(), episode) is not (("movie", null) or ("series", not null)))
            throw new ArgumentException("Select a movie or a specific series episode.", nameof(episode));

        var label = episode is null ? title.Name : $"{title.Name} · S{episode.Season:00}E{episode.Number:00}";
        var session = new PlaybackSession(profileId, title.ContentId, episode?.VideoId ?? title.ContentId,
            label, episode?.Season, episode?.Number) { IsCatalog = true };
        return new PlaybackRequest(session, source.Url);
    }

    public Task<LocalVideo> AddAsync(string selectedPath, CancellationToken ct = default) =>
        files.AddAsync(profileId, selectedPath, ct);

    public Task RemoveAsync(LocalVideo video, CancellationToken ct = default) =>
        files.RemoveAsync(profileId, video.Path, ct);

    public static IReadOnlyList<LibraryEntry> Project(IReadOnlyList<LocalVideo> files,
        IReadOnlyList<PlaybackProgress> history, IReadOnlyList<LibraryTitle> titles,
        IReadOnlyList<LibraryTitle>? discovered = null)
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

        var result = new List<LibraryEntry>(files.Count + titles.Count + (discovered?.Count ?? 0));
        foreach (var video in files)
        {
            var title = new LibraryTitle(video.Path, "local", video.Title);
            result.Add(new LibraryEntry(title, video, latest.GetValueOrDefault(video.Path)));
        }

        foreach (var title in titles)
            result.Add(new LibraryEntry(title, null, CatalogProgress(title)));
        if (discovered != null)
            foreach (var title in discovered)
                result.Add(new LibraryEntry(title, null, CatalogProgress(title)) { InLibrary = false });
        return result;

        PlaybackProgress? CatalogProgress(LibraryTitle title) =>
            title.CatalogKey() is { } key ? catalog.GetValueOrDefault(key) : null;
    }
}
