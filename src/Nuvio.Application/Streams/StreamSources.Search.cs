using Nuvio.Application.Library;
using Nuvio.Application.Plugins;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Streams;

public sealed partial class StreamSources
{
    // One unlocked profile owns this list. Reuse short-lived stream links in memory only.
    private const int Capacity = 12;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);
    private readonly Lock gate = new();
    private readonly List<Search> searches = [];

    private sealed record Key(string Type, string Id, int? Tmdb, string? Video, int? Season, int? Number,
        IReadOnlyList<SavedCatalog> Catalogs, IReadOnlyList<PluginRepository> Plugins);

    private sealed class Search
    {
        public Key Key { get; }
        public CancellationTokenSource Stop { get; } = new();
        public Lazy<Task<IReadOnlyList<StreamOption>>> Work { get; }
        public int Readers;
        public long? Completed;

        public Search(Key key, Func<CancellationToken, Task<IReadOnlyList<StreamOption>>> query)
        {
            Key = key;
            Work = new(() => query(Stop.Token));
        }
    }

    public async Task<IReadOnlyList<StreamOption>> FindAsync(LibraryTitle title, int? tmdb, Episode? episode,
        CancellationToken ct, bool refresh = false)
    {
        ct.ThrowIfCancellationRequested();
        var key = new Key(title.ContentType, title.ContentId, tmdb, episode?.VideoId, episode?.Season,
            episode?.Number, catalog.Installed, plugins.Repositories);
        Search entry;
        lock (gate)
        {
            searches.RemoveAll(s => s.Completed is long finished && (clock.GetElapsedTime(finished) >= Lifetime ||
                s.Key.Catalogs != key.Catalogs || s.Key.Plugins != key.Plugins || refresh && s.Key == key));
            var shared = searches.Find(s => s.Key == key);
            if (shared == null)
            {
                shared = new(key, token => QueryAsync(title, tmdb, episode, key.Catalogs, key.Plugins, token));
                searches.Add(shared);
            }
            entry = shared;
            entry.Readers++;
        }

        var work = entry.Work.Value;
        try
        {
            var result = await work.WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (key.Catalogs != catalog.Installed || key.Plugins != plugins.Repositories) throw ProvidersChanged();
            return result;
        }
        finally
        {
            bool finished = false;
            lock (gate)
            {
                if (--entry.Readers == 0 && entry.Completed == null)
                {
                    finished = true;
                    searches.Remove(entry);
                    if (work.IsCompletedSuccessfully && work.Result.Count != 0 &&
                        key.Catalogs == catalog.Installed && key.Plugins == plugins.Repositories)
                    {
                        entry.Completed = clock.GetTimestamp();
                        searches.Add(entry);
                        if (searches.Count(s => s.Completed != null) > Capacity)
                            searches.RemoveAt(searches.FindIndex(s => s.Completed != null));
                    }
                }
            }
            if (finished)
            {
                if (!work.IsCompleted) entry.Stop.Cancel();
                entry.Stop.Dispose();
            }
        }
    }
}
