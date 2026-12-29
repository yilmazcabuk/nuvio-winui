using Nuvio.Application.Playback;
using Nuvio.Domain.Playback;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed record HistoryCursor(int ProfileIndex, long WatchProgressEventId, long WatchedItemsEventId);
    private sealed record HistoryOverview(HistoryCursor[] Profiles);
    private sealed record HistoryPushResponse(int Applied, long LatestEventId);
    // Watch progress uses entries/entry. Watched uses items/item, matching the application records directly.
    private sealed record ProgressSnapshot(ProgressEntry[] Entries, long Cursor);
    private sealed record ProgressEvent(long EventId, string Operation, ProgressChange Entry);
    private sealed record ProgressChange(string ProgressKey, string? ContentId = null, string? ContentType = null,
        string? VideoId = null, int? Season = null, int? Episode = null, long? Position = null, long? Duration = null,
        long? LastWatched = null)
    {
        public ProgressEntry Decode(string operation)
        {
            // The native tombstone normally repeats the old metadata. Only its exact key identifies the deletion.
            if (string.IsNullOrWhiteSpace(ProgressKey) || ProgressKey != ProgressKey.Trim()) throw InvalidResponse();
            if (operation != "delete" && (string.IsNullOrWhiteSpace(ContentId) || string.IsNullOrWhiteSpace(ContentType)
                || VideoId == null || Position is null or < 0 || Duration is null or < 0 || LastWatched == null))
                throw InvalidResponse();
            return new(ProgressKey, ContentId ?? "", ContentType ?? "", VideoId ?? "", Season, Episode,
                Position ?? 0, Duration ?? 0, LastWatched ?? 0);
        }
    }
    private sealed record ProgressPage(ProgressEvent[] Events, long NextCursor, bool HasMore);

    private static bool LargeHistoryResponse<T>() =>
        typeof(T) == typeof(ProgressSnapshot) || typeof(T) == typeof(ProgressPage) ||
        typeof(T) == typeof(HistorySnapshot<WatchedItem>) || typeof(T) == typeof(HistoryPage<WatchedItem>);

    private sealed partial class ProfileSync
    {
        private static string ProgressPath(int slot) => FormattableString.Invariant($"sync/profiles/{slot}/watch-progress");
        private static string WatchedPath(int slot) => FormattableString.Invariant($"sync/profiles/{slot}/watched");

        public async Task<HistoryCursors> GetHistoryCursorsAsync(int slot, CancellationToken ct)
        {
            var data = await AuthorizedAsync<HistoryOverview>("sync/overview", null, ct).ConfigureAwait(false);
            HistoryCursor? selected = null;
            foreach (var row in data.Profiles)
            {
                if (row == null) throw InvalidResponse();
                if (row.ProfileIndex != slot) continue;
                if (selected != null || row.WatchProgressEventId < 0 || row.WatchedItemsEventId < 0) throw InvalidResponse();
                selected = row;
            }
            if (selected == null) throw InvalidResponse();
            return new HistoryCursors(selected.WatchProgressEventId, selected.WatchedItemsEventId);
        }

        public async Task<HistorySnapshot<ProgressEntry>> ProgressSnapshotAsync(int slot, CancellationToken ct)
        {
            var data = await AuthorizedAsync<ProgressSnapshot>(ProgressPath(slot), null, ct).ConfigureAwait(false);
            if (data.Cursor < 0 || data.Entries.Any(InvalidProgress) ||
                data.Entries.DistinctBy(row => row.ProgressKey).Count() != data.Entries.Length) throw InvalidResponse();
            return new HistorySnapshot<ProgressEntry>(data.Entries, data.Cursor);
        }

        public async Task<HistorySnapshot<WatchedItem>> WatchedSnapshotAsync(int slot, CancellationToken ct)
        {
            var data = await AuthorizedAsync<HistorySnapshot<WatchedItem>>(WatchedPath(slot), null, ct)
                .ConfigureAwait(false);
            if (data.Cursor < 0 || data.Items.Any(InvalidWatched) ||
                data.Items.DistinctBy(row => (row.ContentType, row.ContentId, row.Season, row.Episode)).Count() != data.Items.Count)
                throw InvalidResponse();
            return data;
        }

        private static string DeltaPath(string path, long since, int limit)
        {
            if (since < 0 || limit is < 1 or > 1000) throw new ArgumentOutOfRangeException();
            return FormattableString.Invariant($"{path}/deltas?since_event_id={since}&limit={limit}");
        }

        public async Task<HistoryPage<ProgressEntry>> ProgressDeltasAsync(int slot, long since, int limit, CancellationToken ct)
        {
            var page = await AuthorizedAsync<ProgressPage>(DeltaPath(ProgressPath(slot), since, limit), null, ct)
                .ConfigureAwait(false);
            if (page.Events.Length > limit) throw InvalidResponse();
            var events = page.Events.Select(e => e?.Entry == null ? throw InvalidResponse() :
                new HistoryDelta<ProgressEntry>(e.EventId, e.Operation, e.Entry.Decode(e.Operation))).ToArray();
            return ValidatePage(new HistoryPage<ProgressEntry>(events, page.NextCursor, page.HasMore), since, limit);
        }

        public async Task<HistoryPage<WatchedItem>> WatchedDeltasAsync(int slot, long since, int limit, CancellationToken ct)
        {
            var page = await AuthorizedAsync<HistoryPage<WatchedItem>>(DeltaPath(WatchedPath(slot), since, limit), null, ct)
                .ConfigureAwait(false);
            return ValidatePage(page, since, limit, InvalidWatched);
        }

        private static HistoryPage<T> ValidatePage<T>(HistoryPage<T> page, long since, int limit, Func<T, bool>? invalid = null)
        {
            if (page.Events.Count > limit || page.HasMore && page.Events.Count == 0) throw InvalidResponse();
            var cursor = since;
            foreach (var change in page.Events)
            {
                if (change == null || change.EventId <= cursor || change.Operation is not ("upsert" or "delete") ||
                    invalid?.Invoke(change.Item) == true) throw InvalidResponse();
                cursor = change.EventId;
            }
            if (page.NextCursor != cursor) throw InvalidResponse();
            return page;
        }

        private static bool InvalidProgress(ProgressEntry? entry) =>
            entry == null || string.IsNullOrWhiteSpace(entry.ProgressKey) || entry.ProgressKey != entry.ProgressKey.Trim() ||
            string.IsNullOrWhiteSpace(entry.ContentId) || string.IsNullOrWhiteSpace(entry.ContentType) ||
            entry.Position < 0 || entry.Duration < 0;

        private static bool InvalidWatched(WatchedItem? item) =>
            item == null || string.IsNullOrWhiteSpace(item.ContentId) || string.IsNullOrWhiteSpace(item.ContentType);

        public async Task PushProgressAsync(int slot, IReadOnlyList<ProgressEntry> entries, CancellationToken ct)
        {
            if (entries.Count is < 1 or > 500 || entries.Any(e => InvalidProgress(e) ||
                    !HistoryIdentity.SafeToken(e.ProgressKey) || !HistoryIdentity.SafeToken(e.ContentId) ||
                    !HistoryIdentity.SafeToken(e.VideoId) ||
                    HistoryIdentity.ForCatalog(e.ContentType, e.ContentId, e.Season, e.Episode) == null) ||
                entries.DistinctBy(row => row.ProgressKey).Count() != entries.Count)
                throw new HistorySyncException("Invalid progress upload.");
            var result = await AuthorizedAsync<HistoryPushResponse>(ProgressPath(slot), new { entries }, ct, HttpMethod.Put)
                .ConfigureAwait(false);
            // The API counts changes. An identical retry or a checkpoint older than the server's is a no-op.
            if (result.Applied < 0 || result.Applied > entries.Count || result.LatestEventId < 0)
                throw new HistorySyncException("The server returned an invalid progress acknowledgement.");
        }

        public async Task DeleteProgressAsync(int slot, string progressKey, CancellationToken ct)
        {
            if (!HistoryIdentity.SafeToken(progressKey))
                throw new HistorySyncException("This progress key cannot be safely removed on the server.");
            var path = $"{ProgressPath(slot)}/{Uri.EscapeDataString(progressKey)}";
            if (!await AuthorizedAsync<bool>(path, null, ct, HttpMethod.Delete).ConfigureAwait(false))
                throw new HistorySyncException("The server did not confirm progress removal.");
        }

        public Task PushWatchedAsync(int slot, IReadOnlyList<WatchedItem> items, CancellationToken ct) =>
            WriteWatchedAsync(WatchedPath(slot), HttpMethod.Put, items, ct);

        public Task DeleteWatchedAsync(int slot, IReadOnlyList<WatchedItem> items, CancellationToken ct) =>
            WriteWatchedAsync(WatchedPath(slot) + "/delete", HttpMethod.Post, items, ct);

        private async Task WriteWatchedAsync(string path, HttpMethod method, IReadOnlyList<WatchedItem> items, CancellationToken ct)
        {
            if (items.Count is < 1 or > 500 || items.Any(item => InvalidWatched(item) ||
                    !HistoryIdentity.SafeToken(item.ContentId) ||
                    HistoryIdentity.ForCatalog(item.ContentType, item.ContentId, item.Season, item.Episode) == null))
                throw new HistorySyncException("Invalid watched history upload.");
            var result = await AuthorizedAsync<HistoryPushResponse>(path, new { items }, ct, method).ConfigureAwait(false);
            // Stale or repeated watched writes and already absent deletes are successful no-ops.
            if (result.Applied < 0 || result.Applied > items.Count || result.LatestEventId < 0)
                throw new HistorySyncException("The server returned an invalid watched history acknowledgement.");
        }
    }
}
