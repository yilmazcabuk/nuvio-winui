using System.Runtime.CompilerServices;
using Nuvio.Application.Streams;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Library;

/// <summary>Resolve the most recent completed series without blocking Home on a slow provider.</summary>
public sealed class NextUpResolver(ProfileCatalog catalog, TimeProvider clock)
{
    private const int InitialLimit = 32;
    private const int ParallelRequests = 4;
    private sealed record Result(Episode? Episode, DateTimeOffset Expires);
    private readonly object gate = new();
    private readonly Dictionary<NextUpKey, Result> cache = [];
    private SavedCatalog? source;

    public async IAsyncEnumerable<LibraryEntry> ResolveAsync(IReadOnlyList<LibraryEntry> entries,
        IReadOnlyList<NextUpKey> hidden, [EnumeratorCancellation] CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var provider = catalog.Current;
        if (provider == null) yield break;

        var candidates = entries.Where(e => e.Completion != null)
            .OrderByDescending(e => e.Completion!.WatchedAt)
            .DistinctBy(e => e.Title.ContentId).Take(InitialLimit).ToArray();
        var keys = candidates.Select(e => e.Completion!.Key).ToHashSet();
        lock (gate)
        {
            if (provider != source) cache.Clear();
            source = provider;
            foreach (var key in cache.Keys.Where(k => !keys.Contains(k)).ToArray()) cache.Remove(key);
        }

        using var run = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = new List<Task<LibraryEntry?>>(ParallelRequests);
        try
        {
            foreach (var entry in candidates)
            {
                ct.ThrowIfCancellationRequested();
                if (catalog.Current != provider) yield break;
                var key = entry.Completion!.Key;
                if (hidden.Contains(key))
                {
                    yield return entry with { NextUpHidden = true };
                    continue;
                }
                Result? saved;
                lock (gate) saved = provider == source ? cache.GetValueOrDefault(key) : null;
                if (saved != null && saved.Expires > clock.GetUtcNow())
                {
                    if (saved.Episode != null) yield return entry with { NextEpisode = saved.Episode };
                    continue;
                }
                pending.Add(LoadAsync(entry, provider, run.Token));
                if (pending.Count == ParallelRequests && await TakeAsync() is { } ready) yield return ready;
            }
            while (pending.Count > 0)
                if (await TakeAsync() is { } ready) yield return ready;
        }
        finally { run.Cancel(); }

        async Task<LibraryEntry?> TakeAsync()
        {
            var finished = await Task.WhenAny(pending).ConfigureAwait(false);
            pending.Remove(finished);
            var entry = await finished.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (entry == null || catalog.Current != provider) return null;
            lock (gate)
            {
                if (source != provider || ct.IsCancellationRequested) return null;
                cache[entry.Completion!.Key] = new(entry.NextEpisode, clock.GetUtcNow().AddMinutes(5));
            }
            return entry.NextEpisode == null ? null : entry;
        }
    }

    private async Task<LibraryEntry?> LoadAsync(LibraryEntry entry, SavedCatalog provider, CancellationToken ct)
    {
        try
        {
            var episodes = await catalog.Streams.EpisodesAsync(provider.Manifest, entry.Title.ContentId, ct)
                .ConfigureAwait(false);
            return entry with { NextEpisode = entry.Completion!.Resolve(episodes, clock.GetUtcNow()) };
        }
        catch (StreamDiscoveryException) { return null; }
    }
}
