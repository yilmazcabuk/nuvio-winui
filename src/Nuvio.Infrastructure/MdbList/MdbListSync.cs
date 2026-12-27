using System.Globalization;
using System.Text.Json;
using Nuvio.Application.Tracking;
using Nuvio.Domain.Tracking;

namespace Nuvio.Infrastructure.Tracking;

public sealed partial class TrackingRemote
{
    private async Task<TrackingSnapshot> MdbListAsync(TrackerState previous, CancellationToken ct)
    {
        var account = previous.Account;
        var lists = new List<TrackingList>();
        async Task ReadList(string key, string label, string path, bool writable)
        {
            if (lists.Count >= 100 || lists.Any(l => l.Id == key)) throw Invalid();
            var rows = new List<TrackingTitle?>();
            if (!previous.HiddenLists.Contains(key))
                await MdbPages(account, path + "?limit=1000&unified=true&append_to_response=poster,description,genres",
                    payload =>
                    {
                        void Import(JsonElement array, bool? series = null)
                        {
                            foreach (var row in Rows(array))
                            {
                                var type = Text(row, "mediatype") ?? Text(row, "type");
                                if (type is "episode" or "season") continue;
                                var show = type switch
                                {
                                    "show" or "series" or "tv" => true,
                                    "movie" => false,
                                    null when series.HasValue => series.Value,
                                    _ => throw Invalid()
                                };
                                if (series.HasValue && series.Value != show) throw Invalid();
                                rows.Add(Media(row, show, listItem: true) ?? throw Invalid());
                                if (rows.Count > 50_000) throw Invalid();
                            }
                        }
                        if (payload.ValueKind == JsonValueKind.Array) Import(payload);
                        else if (Field(payload, "items").ValueKind == JsonValueKind.Array) Import(Field(payload, "items"));
                        else
                        {
                            var movies = Field(payload, "movies");
                            var shows = Field(payload, "shows");
                            if (movies.ValueKind == JsonValueKind.Array) Import(movies, false);
                            if (shows.ValueKind == JsonValueKind.Array) Import(shows, true);
                            if (movies.ValueKind != JsonValueKind.Array && shows.ValueKind != JsonValueKind.Array) throw Invalid();
                        }
                    }, ct).ConfigureAwait(false);
            lists.Add(new(key, label, writable, Unique(rows)));
        }

        await ReadList("watchlist", "Watchlist", "/watchlist/items", true);
        var owned = await Get(account, "/lists/user?unified=false&sort=ranked", ct).ConfigureAwait(false);
        foreach (var row in Rows(owned.Body))
        {
            if (Text(row, "user_id") is { } user && user != account.Subject) continue;
            var type = Text(row, "type");
            var dynamicList = type == "dynamic" || Field(row, "dynamic").ValueKind == JsonValueKind.True;
            if (!dynamicList && type != "static") continue;
            var id = ListId(Text(row, "id") ?? (Field(row, "ids") is { ValueKind: JsonValueKind.Array } ids &&
                ids.GetArrayLength() == 1 ? ids[0].ToString() : null));
            await ReadList((dynamicList ? "dynamic:" : "list:") + id, Label(row), $"/lists/{id}/items", !dynamicList);
        }

        foreach (var prefix in new[] { "external:", "liked:" })
        {
            var start = lists.Count;
            try
            {
                var group = new List<JsonElement>();
                if (prefix == "external:")
                    group.AddRange(Rows((await Get(account, "/external/lists/user", ct)).Body));
                else
                    await MdbPages(account, "/lists/liked?limit=100", p => group.AddRange(Rows(Field(p, "lists"))), ct);
                foreach (var row in group)
                {
                    if (prefix == "liked:" && Text(row, "user_id") == account.Subject) continue;
                    var id = ListId(Text(row, "id"));
                    var path = prefix == "external:" ? "/external/lists/" : "/lists/";
                    await ReadList(prefix + id, Label(row), path + id + "/items", false);
                }
            }
            catch (TrackingException e) when (e.Reason is TrackingFailure.Unavailable or TrackingFailure.Rejected)
            {
                lists.RemoveRange(start, lists.Count - start);
                lists.AddRange(previous.Snapshot.Lists.Where(l => l.Id.StartsWith(prefix, StringComparison.Ordinal)));
            }
        }

        var watched = new List<TrackingTitle?>();
        await MdbPages(account, "/sync/watched?limit=1000&append_to_response=poster", payload =>
        {
            var valid = false;
            foreach (var name in new[] { "movies", "shows", "episodes", "seasons" })
            {
                if (Field(payload, name).ValueKind != JsonValueKind.Array) continue;
                valid = true;
                foreach (var row in Rows(Field(payload, name)))
                {
                    var item = Item(row);
                    if (item == null) continue;
                    if ((item.HasEpisode || !item.Series) && HasWatchTime(row)) watched.Add(item);
                    if (Field(row, "seasons").ValueKind != JsonValueKind.Array) continue;
                    foreach (var season in Rows(Field(row, "seasons")))
                    foreach (var episode in Rows(Field(season, "episodes")))
                        if (HasWatchTime(episode))
                            watched.Add(Episode(item, episode, Number(season, "number") ?? Number(season, "season")));
                }
            }
            if (!valid) throw Invalid();
        }, ct);
        var playback = await Get(account, "/sync/playback", ct).ConfigureAwait(false);
        return new(lists.ToArray(), Playback(playback.Body), Unique(watched));
    }

    private static bool HasWatchTime(JsonElement row)
    {
        var time = Text(row, "last_watched_at") ?? Text(row, "watched_at");
        if (time == null) return false;
        if (DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _) ||
            long.TryParse(time, out var epoch) && epoch > 0) return true;
        throw Invalid();
    }

    private async Task MdbPages(TrackingAccount account, string path, Action<JsonElement> read, CancellationToken ct)
    {
        var visited = new HashSet<string>();
        var query = "";
        for (var page = 0; page < 100; page++)
        {
            if (!visited.Add(query)) throw Invalid();
            var reply = await Get(account, path + query, ct).ConfigureAwait(false);
            read(reply.Body);
            var part = Field(reply.Body, "pagination");
            if (part.ValueKind != JsonValueKind.Object) part = reply.Body;
            if ((Text(part, "next_cursor") ?? reply.Cursor) is { Length: > 0 } cursor)
            {
                if (cursor.Length > 1024) throw Invalid();
                query = "&cursor=" + Uri.EscapeDataString(cursor);
                continue;
            }
            var offset = Number(part, "offset");
            var limit = Number(part, "limit");
            var total = Number(part, "total");
            if (!reply.More && Field(part, "has_more").ValueKind != JsonValueKind.True &&
                !(offset + (long?)limit < total)) return;
            if (offset is not >= 0 || limit is not > 0) throw Invalid();
            query = "&offset=" + ((long)offset + limit);
        }
        throw Invalid();
    }
}
