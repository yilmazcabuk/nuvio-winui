using System.Runtime.CompilerServices;
using Nuvio.Application.Streams;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Library;

/// <summary>Resolve Next Up and optional resume artwork within one per-profile request budget.</summary>
public sealed class NextUpResolver(ProfileCatalog catalog, TimeProvider clock)
{
    private const int InitialLimit = 32;
    private const int MaxCandidates = 300;
    private const int ParallelRequests = 4;
    private enum Kind { Next, Resume, Premiere }
    private readonly record struct Lookup(NextUpKey Key, Kind Kind);
    private readonly record struct Candidate(LibraryEntry Entry, Lookup Lookup, long Activity)
    {
        public Episode? SelectEpisode(IReadOnlyList<Episode> episodes, DateTimeOffset now, bool showUnaired,
            out DateTimeOffset? reconsiderAt)
        {
            reconsiderAt = null;
            var key = Lookup.Key;
            return Lookup.Kind switch
            {
                Kind.Resume => new Episode(Entry.Progress!.Session.VideoId, key.Season, key.Number, "")
                    .ResolveForResume(episodes),
                Kind.Premiere => new Episode("", 1, 1, "").ResolveForResume(episodes),
                _ => Entry.Completion!.Resolve(episodes, now, showUnaired, out reconsiderAt)
            };
        }
    }
    private sealed record Result(Episode? Episode, DateTimeOffset Expires, DateTimeOffset? ReconsiderAt, bool ArtworkChecked);
    private readonly object gate = new();
    private readonly Dictionary<Lookup, Result> cache = [];
    private readonly SemaphoreSlim requests = new(ParallelRequests);
    private IReadOnlyList<SavedCatalog>? source;
    private (bool ShowUnaired, bool PreferFurthest) preferences;
    private long generation;
    private DateTimeOffset? nextRefresh;

    /// <summary>One release-driven wake-up for the active shelf. The caller owns its lifetime.</summary>
    public TimeSpan? NextRefreshDelay
    {
        get
        {
            lock (gate)
            {
                if (source != catalog.Installed || nextRefresh == null) return null;
                var wait = nextRefresh.Value - clock.GetUtcNow() + TimeSpan.FromSeconds(1);
                return TimeSpan.FromTicks(Math.Clamp(wait.Ticks, TimeSpan.TicksPerSecond, 6 * TimeSpan.TicksPerHour));
            }
        }
    }

    public async IAsyncEnumerable<LibraryEntry> ResolveAsync(IReadOnlyList<LibraryEntry> entries,
        IReadOnlyList<NextUpKey> hidden, [EnumeratorCancellation] CancellationToken ct,
        bool showUnairedNextUp = false, bool preferFurthestEpisode = true, bool includeResumeArtwork = false,
        bool showPremieres = false)
    {
        ct.ThrowIfCancellationRequested();
        var installed = catalog.Installed;
        long version;
        lock (gate)
        {
            version = ++generation;
            nextRefresh = null;
            if (installed != source) cache.Clear();
            else if (preferences != (showUnairedNextUp, preferFurthestEpisode))
                foreach (var key in cache.Keys.Where(k => k.Kind == Kind.Next).ToArray()) cache.Remove(key);
            source = installed;
            preferences = (showUnairedNextUp, preferFurthestEpisode);
        }
        var providers = installed.Where(p => p.Enabled && !p.SubtitleOnly).ToArray();
        if (providers.Length == 0) yield break;

        var dismissed = hidden.ToHashSet();
        var candidates = Candidates(entries, preferFurthestEpisode, includeResumeArtwork)
            .OrderByDescending(c => c.Activity)
            .ThenByDescending(c => c.Lookup.Key.Season)
            .ThenByDescending(c => c.Lookup.Key.Number)
            .Concat(showPremieres ? Premieres(entries, dismissed, clock.GetLocalNow().Year) : [])
            .DistinctBy(c => c.Lookup.Key.ContentId);
        var keys = new HashSet<Lookup>();
        var queue = new List<Candidate>();
        foreach (var candidate in candidates)
        {
            if (!Current()) yield break;
            var key = candidate.Lookup;
            if (key.Kind != Kind.Resume && dismissed.Contains(key.Key))
            {
                yield return candidate.Entry with { NextUpHidden = true };
                continue;
            }
            if (keys.Count >= MaxCandidates) continue;
            keys.Add(key);
            Result? saved;
            lock (gate) saved = version == generation ? cache.GetValueOrDefault(key) : null;
            if (saved == null || saved.Expires <= clock.GetUtcNow() || includeResumeArtwork && !saved.ArtworkChecked)
                queue.Add(candidate);
            else if (Suggest(candidate, saved) is { } cached) yield return cached;
        }
        lock (gate)
        {
            if (generation != version) yield break;
            foreach (var key in cache.Keys.Where(k => !keys.Contains(k)).ToArray()) cache.Remove(key);
        }

        if (queue.Count == 0) yield break;
        // Index cached series once per shelf. A stream-only add-on can be first in the profile.
        var series = providers.Length == 1 ? null : providers.ToDictionary(p => p,
            p => p.Titles.Where(t => t.CatalogType() == "series").Select(t => t.ContentId).ToHashSet(StringComparer.Ordinal));

        IEnumerable<SavedCatalog> ProvidersFor(string id) => series == null ? providers : providers.OrderBy(p =>
            series[p].Contains(id) ? 0 : p.Catalogs.Any(row => row.Type == "series") ? 1 : 2);

        // Finish the initial shelf before starting deferred work. Keep only four live tasks,
        // so leaving Home or stopping enumeration does not enqueue the rest of the catalog.
        using var run = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = new List<Task<(Candidate Candidate, Result? Match)>>(ParallelRequests);
        try
        {
            var index = 0;
            var end = Math.Min(InitialLimit, queue.Count);
            while (index < queue.Count || pending.Count != 0)
            {
                if (index == end && pending.Count == 0)
                {
                    await Task.Yield();
                    end = queue.Count;
                }
                while (index < end && pending.Count < ParallelRequests)
                {
                    if (!Current()) yield break;
                    pending.Add(LoadAsync(queue[index++]));
                }
                var finished = await Task.WhenAny(pending).WaitAsync(ct).ConfigureAwait(false);
                pending.Remove(finished);
                var (candidate, match) = await finished.ConfigureAwait(false);
                if (!Current()) yield break;
                if (match == null) continue;
                lock (gate)
                {
                    if (generation != version) yield break;
                    cache[candidate.Lookup] = match;
                }
                if (Suggest(candidate, match) is { } suggestion) yield return suggestion;
            }
        }
        finally { run.Cancel(); }

        LibraryEntry? Suggest(Candidate candidate, Result match)
        {
            var entry = candidate.Entry;
            var episode = match.Episode;
            if (candidate.Lookup.Kind == Kind.Resume)
                return episode == null ? null : entry with { ResumeMetadata = episode };
            var now = clock.GetUtcNow();
            var change = match.ReconsiderAt;
            if (episode?.Released is { } release)
            {
                if (entry.IsPremiere) change = now + SeriesPremiere.UntilChange(release, now, showUnairedNextUp);
                else if (release > now && (change == null || release < change)) change = release;
            }
            if (change != null)
            {
                lock (gate)
                {
                    if (generation != version) return null;
                    if (nextRefresh == null || change < nextRefresh) nextRefresh = change;
                }
            }
            if (episode == null) return null;
            var seed = entry.IsPremiere
                ? SeriesPremiere.Suggest(entry.Title.ContentId, episode, now, showUnairedNextUp)
                : entry.Completion;
            return seed == null ? null : entry with { Completion = seed, NextEpisode = episode, IsUpcoming = episode.Released > now };
        }

        bool Current()
        {
            ct.ThrowIfCancellationRequested();
            return version == Volatile.Read(ref generation) && installed == catalog.Installed;
        }

        async Task<(Candidate, Result?)> LoadAsync(Candidate candidate)
        {
            var token = run.Token;
            await requests.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var entry = candidate.Entry;
                Episode? next = null;
                DateTimeOffset? reconsiderAt = null;
                var responded = false;
                foreach (var provider in ProvidersFor(entry.Title.ContentId))
                {
                    if (!Current()) return (candidate, null);
                    if (provider.SubtitleOnly) continue;
                    IReadOnlyList<Episode> episodes;
                    try
                    {
                        episodes = await catalog.Streams.EpisodesAsync(provider.Manifest, entry.Title.ContentId, token)
                            .ConfigureAwait(false);
                    }
                    catch (StreamDiscoveryException) { continue; }
                    responded = true;
                    if (episodes.Count == 0) continue;

                    // Once selected, only borrow a still for that exact episode. Keep its ID, title and release.
                    if (next != null)
                    {
                        if (next.ResolveForResume(episodes) is not { } other || !LibraryQuery.HasEpisodeThumbnail(entry, other))
                            continue;
                        next = next with { Thumbnail = other.Thumbnail };
                        break;
                    }
                    next = candidate.SelectEpisode(episodes, clock.GetLocalNow(), showUnairedNextUp, out reconsiderAt);
                    if (next == null && candidate.Lookup.Kind == Kind.Resume) continue;
                    // A real episode list remains authoritative for Next Up ordering and unaired releases.
                    if (next == null || !includeResumeArtwork || LibraryQuery.HasEpisodeThumbnail(entry, next)) break;
                }
                if (!responded) return (candidate, null);
                // Keep the raw pilot, including future dates. Each refresh rechecks the moving window.
                var now = clock.GetLocalNow();
                var expires = entry.IsPremiere && next?.Released != null ? now.AddHours(12) : now.AddMinutes(5);
                if (reconsiderAt < expires) expires = reconsiderAt.Value;
                var artworkChecked = includeResumeArtwork || next == null || LibraryQuery.HasEpisodeThumbnail(entry, next);
                return (candidate, new Result(next, expires, reconsiderAt, artworkChecked));
            }
            finally { requests.Release(); }
        }
    }

    private static IEnumerable<Candidate> Candidates(IReadOnlyList<LibraryEntry> entries,
        bool preferFurthestEpisode, bool includeResumeArtwork)
    {
        foreach (var raw in entries)
        {
            if (raw.IsPremiere) continue;
            var entry = raw.WithCompletionPolicy(preferFurthestEpisode);
            if (entry.Completion is { } completed)
                yield return new(entry, new(completed.Key, Kind.Next), completed.WatchedAt);
            else if (includeResumeArtwork && entry.CanResume && entry.Progress?.Session is
                { IsCatalog: true, SeasonNumber: int season, EpisodeNumber: int episode })
            {
                var key = new NextUpKey(entry.Title.ContentId, season, episode);
                if (key.IsValidForResume()) yield return new(entry, new(key, Kind.Resume), entry.ContinueAt);
            }
        }
    }

    private static IEnumerable<Candidate> Premieres(IReadOnlyList<LibraryEntry> entries,
        HashSet<NextUpKey> dismissed, int currentYear)
    {
        var shown = entries.Where(e => e.Progress?.Session is { IsCatalog: true, SeasonNumber: not null } &&
                (e.CanResume || e.Completion != null && !dismissed.Contains(e.Completion.Key)))
            .ToLookup(e => SeriesPremiere.NameKey(e.Title.Name), e => e.Progress!.Session);
        var saved = entries.Where(e => e.InLibrary && e.File == null && e.Progress == null && !e.PlayedViaAlias &&
                SeriesPremiere.Eligible(e.Title, currentYear))
            .OrderByDescending(e => e.Title.AddedAt)
            .DistinctBy(e => e.Title.ContentId);
        var remaining = SeriesPremiere.CandidateLimit;
        foreach (var entry in saved)
        {
            if (remaining == 0 && dismissed.Count == 0) yield break;
            var key = SeriesPremiere.Key(entry.Title.ContentId);
            var hidden = dismissed.Contains(key);
            if (remaining == 0 && !hidden) continue;
            var name = SeriesPremiere.NameKey(entry.Title.Name);
            if (name.Length > 0 && shown[name].Any(row => SeriesPremiere.MatchesNameAlias(entry.Title.ContentId, row)))
                continue;
            if (!hidden) remaining--;
            yield return new(entry with { IsPremiere = true, Completion = new(key, 0),
                    NextEpisode = null, NextUpHidden = false, IsUpcoming = false },
                new(key, Kind.Premiere), entry.Title.AddedAt);
        }
    }
}
