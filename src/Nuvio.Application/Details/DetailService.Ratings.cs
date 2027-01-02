using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Details;

public sealed partial class DetailService
{
    private sealed record CriticSnapshot(DateTimeOffset At, Tomatometer? Score)
    {
        public bool Fresh(DateTimeOffset now) => At <= now && At > (Score == null ? now.AddMinutes(-15) : now.AddDays(-1));
    }

    // One profile owns these short-lived tasks. A card change cancels that card's wait,
    // while the next card or the opening Details page can still reuse the same lookup.
    private sealed class CriticEntry(MetadataKey key, Task<CriticSnapshot?> work)
    {
        public MetadataKey Key { get; } = key;
        public Task<CriticSnapshot?> Work = work;
    }

    private readonly Lock criticGate = new();
    private readonly List<CriticEntry> criticEntries = [];

    public bool CanLoadTomatometer(LibraryTitle title) => tomatoes != null && portraits != null &&
        Key(title).Manifests.FirstOrDefault() is { } manifest && portraits.Supports(manifest, title.ContentId);

    private static bool MatchesPublicTitle(DetailResult result, MetadataKey key) =>
        result.PublicCredits == true && result.Data.Title.CatalogKey() == (key.Type, key.Id) &&
        (string.IsNullOrEmpty(result.Data.ImdbId) || result.Data.ImdbId == key.Id);

    // The selected provider alone doesn't establish that the title is public. Start a
    // network lookup early only for a matching catalog row or confirmed public snapshot.
    public Task<Tomatometer?> PreviewTomatometerAsync(LibraryTitle title, CancellationToken ct)
    {
        if (tomatoes == null || portraits == null || title.CatalogType() == null) return Task.FromResult<Tomatometer?>(null);
        var key = Key(title, out var inCatalog);
        if (key.Manifests.FirstOrDefault() is not { } manifest || !portraits.Supports(manifest, key.Id))
            return Task.FromResult<Tomatometer?>(null);
        return ReadCriticsAsync(key, inCatalog, false, ct);
    }

    public Task<Tomatometer?> TomatometerAsync(DetailResult result, CancellationToken ct)
    {
        if (tomatoes == null || result.PublicCredits != true || result.Data.Title.CatalogType() == null)
            return Task.FromResult<Tomatometer?>(null);
        var key = Key(result.Data.Title);
        return MatchesPublicTitle(result, key)
            ? ReadCriticsAsync(key, true, result.Offline, ct) : Task.FromResult<Tomatometer?>(null);
    }

    private async Task<Tomatometer?> ReadCriticsAsync(MetadataKey key, bool confirmed, bool offline, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var installed = catalog.Installed;
        CriticEntry entry;
        Task<CriticSnapshot?> current;
        lock (criticGate)
        {
            var match = criticEntries.Find(e => e.Key.Id == key.Id && e.Key.Type == key.Type &&
                e.Key.Locale == key.Locale && e.Key.Manifests.SequenceEqual(key.Manifests));
            if (match == null)
            {
                if (criticEntries.Count >= 64) criticEntries.RemoveAt(0);
                match = new(key, ReadAsync<CriticSnapshot>(key, "tomatometer", CancellationToken.None));
                criticEntries.Add(match);
            }
            entry = match;
            current = entry.Work;
        }

        var cached = await current.WaitAsync(ct).ConfigureAwait(false);
        if (installed != catalog.Installed) return null;
        if (offline || cached?.Fresh(Now) == true) return cached?.Score;
        if (!confirmed)
        {
            var previous = await ReadAsync<DetailResult>(key, "title", ct).ConfigureAwait(false);
            if (previous == null || !MatchesPublicTitle(previous, key) || previous.Offline ||
                previous.FetchedAt is not { } at || at > Now || at <= Now.AddHours(-6)) return null;
        }
        ct.ThrowIfCancellationRequested();
        if (installed != catalog.Installed) return null;
        lock (criticGate)
        {
            if (entry.Work == current) entry.Work = FetchCriticsAsync(key);
            current = entry.Work;
        }
        var refreshed = await current.WaitAsync(ct).ConfigureAwait(false);
        return installed == catalog.Installed ? refreshed?.Score : null;
    }

    private async Task<CriticSnapshot?> FetchCriticsAsync(MetadataKey key)
    {
        var score = await tomatoes!.FindTomatometerAsync(key.Id, key.Type, CancellationToken.None).ConfigureAwait(false);
        var snapshot = new CriticSnapshot(Now, score);
        await WriteAsync(key, "tomatometer", snapshot, CancellationToken.None).ConfigureAwait(false);
        return snapshot;
    }
}
