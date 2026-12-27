using System.Runtime.CompilerServices;
using Nuvio.Application.Streams;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Library;

/// <summary>Resolve the most recent completed series without blocking Home on a slow provider.</summary>
public sealed class NextUpResolver(ProfileCatalog catalog, TimeProvider clock)
{
    private const int InitialLimit = 32;
    private const int MaxCandidates = 300;
    private const int ParallelRequests = 4;
    private sealed record Result(Episode? Episode, DateTimeOffset Expires);
    private readonly object gate = new();
    private readonly Dictionary<NextUpKey, Result> cache = [];
    private readonly SemaphoreSlim requests = new(ParallelRequests);
    private SavedCatalog? source;
    private (bool ShowUnaired, bool PreferFurthest) preferences;
    private long generation;

    public async IAsyncEnumerable<LibraryEntry> ResolveAsync(IReadOnlyList<LibraryEntry> entries,
        IReadOnlyList<NextUpKey> hidden, [EnumeratorCancellation] CancellationToken ct,
        bool showUnairedNextUp = false, bool preferFurthestEpisode = true)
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
        var candidates = entries.Select(entry => entry.WithCompletionPolicy(preferFurthestEpisode))
            .Where(e => e.Completion != null)
            .OrderByDescending(e => e.Completion!.WatchedAt)
            .ThenByDescending(e => e.Completion!.Key.Season)
            .ThenByDescending(e => e.Completion!.Key.Number)
            .DistinctBy(e => e.Title.ContentId);
        var keys = new HashSet<NextUpKey>();
        var queue = new List<LibraryEntry>();
        foreach (var entry in candidates)
        {
            if (!Current()) yield break;
            var key = entry.Completion!.Key;
            if (dismissed.Contains(key))
            {
                yield return entry with { NextUpHidden = true };
                continue;
            }
            if (keys.Count >= MaxCandidates) continue;
            keys.Add(key);
            Result? saved;
            lock (gate) saved = version == generation ? cache.GetValueOrDefault(key) : null;
            if (saved == null || saved.Expires <= clock.GetUtcNow()) queue.Add(entry);
            else if (saved.Episode != null) yield return Suggest(entry, saved.Episode);
        }
        lock (gate)
        {
            if (generation != version) yield break;
            foreach (var key in cache.Keys.Where(k => !keys.Contains(k)).ToArray()) cache.Remove(key);
        }

        // Finish the initial shelf before starting deferred work. Keep only four live tasks,
        // so leaving Home or stopping enumeration does not enqueue the rest of the catalog.
        using var run = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = new List<Task<(LibraryEntry Entry, Result? Match)>>(ParallelRequests);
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
                var (entry, match) = await finished.ConfigureAwait(false);
                if (!Current()) yield break;
                if (match == null) continue;
                lock (gate)
                {
                    if (generation != version) yield break;
                    cache[entry.Completion!.Key] = match;
                }
                if (match.Episode != null) yield return Suggest(entry, match.Episode);
            }
        }
        finally { run.Cancel(); }

        LibraryEntry Suggest(LibraryEntry entry, Episode episode) =>
            entry with { NextEpisode = episode, IsUpcoming = episode.Released > clock.GetUtcNow() };

        bool Current()
        {
            ct.ThrowIfCancellationRequested();
            return version == Volatile.Read(ref generation) && provider == catalog.Current;
        }

        async Task<(LibraryEntry, Result?)> LoadAsync(LibraryEntry entry)
        {
            var token = run.Token;
            await requests.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!Current()) return (entry, null);
                var episodes = await catalog.Streams.EpisodesAsync(provider.Manifest, entry.Title.ContentId, token)
                    .ConfigureAwait(false);
                var now = clock.GetLocalNow();
                var next = entry.Completion!.Resolve(episodes, now, showUnairedNextUp);
                var expires = now.AddMinutes(5);
                // Re-evaluate after a premiere or a change of calendar day, even for a cached miss.
                if (expires.Date != now.Date) expires = new DateTimeOffset(expires.Date, now.Offset);
                if (!showUnairedNextUp)
                    foreach (var episode in episodes)
                        if (episode.Released is { } release && release > now && release < expires) expires = release;
                return (entry, new Result(next, expires));
            }
            catch (StreamDiscoveryException) { return (entry, null); }
            finally { requests.Release(); }
        }
    }
}
