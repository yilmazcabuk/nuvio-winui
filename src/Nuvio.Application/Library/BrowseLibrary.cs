using Nuvio.Application.Playback;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Library;

public sealed record LibraryEntry(LibraryTitle Title, LocalVideo? File, PlaybackProgress? Progress)
{
    public bool InLibrary { get; init; } = true;
    // Display-only alternatives. The original title remains authoritative for sync and playback.
    public string? CatalogBackdrop { get; internal init; }
    public string? CatalogPoster { get; internal init; }
    internal LibraryTitle? CatalogSupplement { get; init; }
    public LibraryTitle Preview() => Title.FillPreview(CatalogSupplement);
    public bool WasWatched => Progress is { IsCompleted: true } or { Watched: not null };
    public bool CanToggleHistory => CanResume || Progress is { HistoryOnly: true, IsCompleted: false };
    public bool CanResume => !HasNextUp && Progress is { IsCompleted: false, HistoryOnly: false }
        && Progress.ResumePosition(0) > 0;
    public NextUp? Completion { get; internal init; }
    public Episode? NextEpisode { get; internal init; }
    // Optional display metadata. Playback always rechecks the saved episode against the current provider.
    public Episode? ResumeMetadata { get; internal init; }
    public bool IsUpcoming { get; internal init; }
    public bool IsPremiere { get; internal init; }
    public bool NextUpHidden { get; internal init; }
    public bool HasNextUp => NextEpisode != null || NextUpHidden;
    public long ContinueAt => HasNextUp ? Completion!.WatchedAt : Progress?.LastUpdatedEpochMs ?? 0;
    internal IReadOnlyDictionary<(int Season, int Number), PlaybackProgress>? Episodes { get; init; }
    internal bool PlayedViaAlias { get; init; }

    internal LibraryEntry WithCompletionPolicy(bool preferFurthestEpisode) =>
        preferFurthestEpisode || Episodes == null ? this : this with { Completion = NextUp.From(Episodes.Values, false) };

    public PlaybackProgress? ProgressFor(Episode episode) =>
        Episodes?.GetValueOrDefault((episode.Season, episode.Number));
}

public sealed class BrowseLibrary(LocalLibraryService files, PlaybackProgressService progress, int profileId,
    PersonalLibrary? customization = null)
{
    public PersonalLibrary Personal { get; } = customization ?? new();

    public async Task<IReadOnlyList<LibraryEntry>> LoadProfileAsync(ProfileCatalog catalog,
        SavedLibraryService saved, IReadOnlyList<LibraryTitle> fixtures, CancellationToken ct)
    {
        var local = files.ListAsync(profileId, ct);
        var history = progress.ListAsync(profileId, ct);
        var collection = saved.ListAsync(ct);
        await Task.WhenAll(local, history, collection).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        var titles = await collection;
        if (fixtures.Count != 0) titles = [.. fixtures, .. titles];
        var discovered = catalog.Discover(titles, out var matches);
        return Project(await local, await history, titles, discovered, matches);
    }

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
        new(LocalSession(video), video.Path);

    private PlaybackSession LocalSession(LocalVideo video) =>
        new(profileId, video.Path, video.Path, video.Title);

    public PlaybackRequest CatalogPlayback(LibraryTitle title, StreamOption source, Episode? episode,
        SavedCatalog? catalog = null) =>
        new(CatalogSession(title, episode), source.Url, catalog?.OriginalLanguageFor(title) ?? title.OriginalLanguage);

    private PlaybackSession CatalogSession(LibraryTitle title, Episode? episode)
    {
        if ((title.CatalogType(), episode) is not (("movie", null) or ("series", not null)))
            throw new ArgumentException("Select a movie or a specific series episode.", nameof(episode));

        var label = episode is null ? title.Name : $"{title.Name} · S{episode.Season:00}E{episode.Number:00}";
        return new PlaybackSession(profileId, title.ContentId, episode?.VideoId ?? title.ContentId,
            label, episode?.Season, episode?.Number) { IsCatalog = true };
    }

    public Task<PlaybackProgress?> MarkWatchedAsync(LibraryEntry entry, Episode? episode, bool watched,
        CancellationToken ct = default)
    {
        var session = entry.File != null ? LocalSession(entry.File) : CatalogSession(entry.Title, episode);
        return progress.MarkWatchedAsync(session, watched, ct);
    }

    public Task<PlaybackProgress?> SetHiddenAsync(LibraryEntry entry, bool hidden, CancellationToken ct = default)
    {
        if (!entry.CanToggleHistory || entry.Progress?.Session.ProfileId != profileId)
            throw new ArgumentException("Choose a saved position on this profile.", nameof(entry));
        return progress.SetHiddenAsync(entry.Progress.Session, hidden, ct);
    }

    public Task<LocalVideo> AddAsync(string selectedPath, CancellationToken ct = default) =>
        files.AddAsync(profileId, selectedPath, ct);

    public Task RemoveAsync(LocalVideo video, CancellationToken ct = default) =>
        files.RemoveAsync(profileId, video.Path, ct);

    public static IReadOnlyList<LibraryEntry> Project(IReadOnlyList<LocalVideo> files,
        IReadOnlyList<PlaybackProgress> history, IReadOnlyList<LibraryTitle> titles,
        IReadOnlyList<LibraryTitle>? discovered = null) =>
        Project(files, history, titles, discovered, null);

    private static IReadOnlyList<LibraryEntry> Project(IReadOnlyList<LocalVideo> files,
        IReadOnlyList<PlaybackProgress> history, IReadOnlyList<LibraryTitle> titles,
        IReadOnlyList<LibraryTitle>? discovered, Dictionary<(string Type, string Id), CatalogMatch>? matches)
    {
        // A cloud ID and an unrelated local path may share display text. Never join them by title.
        var latest = new Dictionary<string, PlaybackProgress>(StringComparer.OrdinalIgnoreCase);
        var catalog = new Dictionary<(string Type, string Id), PlaybackProgress>();
        var series = new Dictionary<string, Dictionary<(int, int), PlaybackProgress>>(StringComparer.Ordinal);
        HashSet<string>? aliases = null;
        foreach (var item in history)
        {
            if (item.Session.IsCatalog)
            {
                var identity = (item.Session.SeasonNumber is null ? "movie" : "series", item.Session.ParentMetaId);
                if (!catalog.TryGetValue(identity, out var current) || current.LastUpdatedEpochMs < item.LastUpdatedEpochMs)
                    catalog[identity] = item;
                if (item.Session is { SeasonNumber: int season, EpisodeNumber: int number } session)
                {
                    // Another catalog can identify a saved show by the video ID of a title no longer listed.
                    if (SeriesPremiere.VideoSeriesId(session.VideoId) is { } alias && alias != session.ParentMetaId)
                        (aliases ??= new(StringComparer.Ordinal)).Add(alias);
                    if (!series.TryGetValue(session.ParentMetaId, out var episodes))
                        series[session.ParentMetaId] = episodes = [];
                    if (!episodes.TryGetValue((season, number), out var prior) || prior.LastUpdatedEpochMs < item.LastUpdatedEpochMs)
                        episodes[(season, number)] = item;
                }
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
            result.Add(CatalogEntry(title, true));
        if (discovered != null)
            foreach (var title in discovered)
                result.Add(CatalogEntry(title, false));
        return result;

        LibraryEntry CatalogEntry(LibraryTitle title, bool saved)
        {
            var key = title.CatalogKey();
            var match = key is { } identity && matches != null ? matches.GetValueOrDefault(identity) : default;
            var episodes = key is ("series", _) ? series.GetValueOrDefault(title.ContentId) : null;
            return new LibraryEntry(title, null, key is { } id ? catalog.GetValueOrDefault(id) : null)
            {
                InLibrary = saved,
                CatalogBackdrop = match.Backdrop,
                CatalogPoster = match.Poster,
                CatalogSupplement = match.Supplement,
                PlayedViaAlias = aliases?.Contains(title.ContentId) == true,
                Episodes = episodes,
                Completion = episodes == null ? null : NextUp.From(episodes.Values)
            };
        }
    }
}
