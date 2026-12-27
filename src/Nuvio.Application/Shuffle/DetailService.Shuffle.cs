using Nuvio.Application.Library;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Shuffle;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Details;

public sealed record ShuffleResult(Episode? Pick, bool SaveFailed = false);

public sealed partial class DetailService
{
    private readonly SemaphoreSlim shuffleGate = new(1);
    private readonly Dictionary<(string Id, bool IncludeWatched), ShuffleCycle> unsaved = [];

    public async Task<ShuffleResult> ShuffleAsync(LibraryEntry entry, TitleDetails details, bool includeWatched,
        Guid visit, CancellationToken ct = default)
    {
        if (entry.File != null || entry.Title.CatalogType() != "series" ||
            entry.Title.CatalogKey() != details.Title.CatalogKey()) return new(null);
        var id = entry.Title.ContentId;
        var key = new MetadataKey([], "series", id, "");
        string section = includeWatched ? "shuffle-all" : "shuffle-unwatched";
        await shuffleGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var state = unsaved.GetValueOrDefault((id, includeWatched)) ??
                await ReadAsync<ShuffleCycle>(key, section, ct).ConfigureAwait(false) ?? ShuffleCycle.Empty;
            var (pick, next) = state.Select(details.Episodes, Now,
                episode => includeWatched || !Watched(entry, episode), visit, Random.Shared);
            var dirty = !ReferenceEquals(state, next) || unsaved.ContainsKey((id, includeWatched));
            bool failed = dirty && !await WriteAsync(key, section, next, ct).ConfigureAwait(false);
            if (failed) unsaved[(id, includeWatched)] = next;
            else unsaved.Remove((id, includeWatched));
            return new(pick, failed);
        }
        finally { shuffleGate.Release(); }
    }

    public static bool Watched(LibraryEntry entry, Episode episode) =>
        entry.ProgressFor(episode) is { IsCompleted: true } or { Watched: not null };
}
