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
    private readonly record struct Lookup(NextUpKey Key, bool Resume);
    private readonly record struct Candidate(LibraryEntry Entry, Lookup Lookup, long Activity);
    private sealed record Result(Episode? Episode, DateTimeOffset Expires);
    private readonly object gate = new();
    private readonly Dictionary<Lookup, Result> cache = [];
    private readonly SemaphoreSlim requests = new(ParallelRequests);
    private SavedCatalog? source;
    private (bool ShowUnaired, bool PreferFurthest) preferences;
    private long generation;

    public async IAsyncEnumerable<LibraryEntry> ResolveAsync(IReadOnlyList<LibraryEntry> entries,
        IReadOnlyList<NextUpKey> hidden, [EnumeratorCancellation] CancellationToken ct,
        bool showUnairedNextUp = false, bool preferFurthestEpisode = true, bool includeResumeArtwork = false)
    {
        ct.ThrowIfCancellationRequested();
        var provider = catalog.Current;
        long version;
        lock (gate)
        {
            version = ++generation;
            if (provider != source || preferences != (showUnairedNextUp, preferFurthestEpisode)) cache.Clear();
            source = provider;
            preferences = (showUnairedNextUp, preferFurthestEpisode);
        }
        if (provider == null) yield break;

        var dismissed = hidden.ToHashSet();
        var candidates = Candidates(entries, preferFurthestEpisode, includeResumeArtwork)
            .OrderByDescending(c => c.Activity)
            .ThenByDescending(c => c.Lookup.Key.Season)
            .ThenByDescending(c => c.Lookup.Key.Number)
            .DistinctBy(c => c.Lookup.Key.ContentId);
        var keys = new HashSet<Lookup>();
        var queue = new List<Candidate>();
        foreach (var candidate in candidates)
        {
            if (!Current()) yield break;
            var key = candidate.Lookup;
            if (!key.Resume && dismissed.Contains(key.Key))
            {
                yield return candidate.Entry with { NextUpHidden = true };
                continue;
            }
            if (keys.Count >= MaxCandidates) continue;
            keys.Add(key);
            Result? saved;
            lock (gate) saved = version == generation ? cache.GetValueOrDefault(key) : null;
            if (saved == null || saved.Expires <= clock.GetUtcNow()) queue.Add(candidate);
            else if (saved.Episode != null) yield return Suggest(candidate, saved.Episode);
        }
        lock (gate)
        {
            if (generation != version) yield break;
            foreach (var key in cache.Keys.Where(k => !keys.Contains(k)).ToArray()) cache.Remove(key);
        }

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
                if (match.Episode != null) yield return Suggest(candidate, match.Episode);
            }
        }
        finally { run.Cancel(); }

        LibraryEntry Suggest(Candidate candidate, Episode episode) => candidate.Lookup.Resume
            ? candidate.Entry with { ResumeMetadata = episode }
            : candidate.Entry with { NextEpisode = episode, IsUpcoming = episode.Released > clock.GetUtcNow() };

        bool Current()
        {
            ct.ThrowIfCancellationRequested();
            return version == Volatile.Read(ref generation) && provider == catalog.Current;
        }

        async Task<(Candidate, Result?)> LoadAsync(Candidate candidate)
        {
            var token = run.Token;
            await requests.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!Current()) return (candidate, null);
                var entry = candidate.Entry;
                var episodes = await catalog.Streams.EpisodesAsync(provider.Manifest, entry.Title.ContentId, token)
                    .ConfigureAwait(false);
                var now = clock.GetLocalNow();
                var key = candidate.Lookup.Key;
                var next = candidate.Lookup.Resume
                    ? new Episode(entry.Progress!.Session.VideoId, key.Season, key.Number, "").ResolveForResume(episodes)
                    : entry.Completion!.Resolve(episodes, now, showUnairedNextUp);
                var expires = now.AddMinutes(5);
                // Re-evaluate after a premiere or a change of calendar day, even for a cached miss.
                if (expires.Date != now.Date) expires = new DateTimeOffset(expires.Date, now.Offset);
                if (!showUnairedNextUp)
                    foreach (var episode in episodes)
                        if (episode.Released is { } release && release > now && release < expires) expires = release;
                return (candidate, new Result(next, expires));
            }
            catch (StreamDiscoveryException) { return (candidate, null); }
            finally { requests.Release(); }
        }
    }

    private static IEnumerable<Candidate> Candidates(IReadOnlyList<LibraryEntry> entries,
        bool preferFurthestEpisode, bool includeResumeArtwork)
    {
        foreach (var raw in entries)
        {
            var entry = raw.WithCompletionPolicy(preferFurthestEpisode);
            if (entry.Completion is { } completed)
                yield return new(entry, new(completed.Key, false), completed.WatchedAt);
            else if (includeResumeArtwork && entry.CanResume && entry.Progress?.Session is
                { IsCatalog: true, SeasonNumber: int season, EpisodeNumber: int episode })
            {
                var key = new NextUpKey(entry.Title.ContentId, season, episode);
                if (key.IsValid()) yield return new(entry, new(key, true), entry.ContinueAt);
            }
        }
    }
}
