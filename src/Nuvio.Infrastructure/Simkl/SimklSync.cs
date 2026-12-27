using System.Text.Json;
using Nuvio.Domain.Tracking;

namespace Nuvio.Infrastructure.Tracking;

public sealed partial class TrackingRemote
{
    private static readonly Dictionary<string, string> Statuses = new()
    {
        ["plantowatch"] = "Plan to watch", ["watching"] = "Watching", ["hold"] = "On hold",
        ["completed"] = "Completed", ["dropped"] = "Dropped"
    };

    private async Task<TrackingSnapshot> SimklAsync(TrackerState previous, CancellationToken ct)
    {
        var account = previous.Account;
        async Task<string> Activities()
        {
            var body = (await Get(account, "/sync/activities", ct).ConfigureAwait(false)).Body;
            return Text(body, "all") ?? throw Invalid();
        }
        var before = previous.Snapshot.Activity;
        var activity = before == null ? null : await Activities().ConfigureAwait(false);
        if (activity != null && activity == before) return previous.Snapshot;

        var lists = Statuses.Keys.ToDictionary(k => k, _ => new List<TrackingTitle>());
        var watched = new List<TrackingTitle>();
        var watchedAt = new Dictionary<(string, int?, int?), long>();
        var completedAt = new Dictionary<(string, bool), long>();
        static long Time(string? stamp) => DateTimeOffset.TryParse(stamp, out var date) ? date.ToUnixTimeMilliseconds() : 0;
        foreach (var group in new[] { "shows", "movies", "anime" })
        {
            var reply = await Get(account, $"/sync/all-items/{group}?extended=full_anime_seasons&episode_watched_at=yes" +
                "&episode_tvdb_id=yes&include_all_episodes=yes&language=en", ct).ConfigureAwait(false);
            if (reply.Body.ValueKind == JsonValueKind.Array && reply.Body.GetArrayLength() == 0) continue;
            foreach (var row in Rows(Field(reply.Body, group)))
            {
                if (Item(row) is not { } title) continue;
                var status = Text(row, "status") ?? "watching";
                if (lists.TryGetValue(status, out var list)) list.Add(title);
                if (status == "completed")
                {
                    if (!title.Series) watched.Add(title);
                    completedAt[(title.Id, title.Series)] = Time(Text(row, "last_watched_at"));
                }
                if (Field(row, "seasons").ValueKind != JsonValueKind.Array) continue;
                foreach (var season in Rows(Field(row, "seasons")))
                foreach (var episode in Rows(Field(season, "episodes")))
                    if (Text(episode, "watched_at") is { } stamp &&
                        Episode(title, episode, Number(season, "number")) is { } mapped)
                    {
                        watched.Add(mapped);
                        watchedAt[(mapped.Id, mapped.Season, mapped.Episode)] = Time(stamp);
                    }
            }
        }

        var playback = Playback((await Get(account, "/sync/playback", ct).ConfigureAwait(false)).Body);
        var hidden = Unique(lists["dropped"].Concat(lists["hold"]));
        var blocked = hidden.Select(t => (t.Id, t.Series)).ToHashSet();
        var active = playback.Where(p => !blocked.Contains((p.Title.Id, p.Title.Series)) &&
            completedAt.GetValueOrDefault((p.Title.Id, p.Title.Series), -1) < p.UpdatedAt &&
            watchedAt.GetValueOrDefault((p.Title.Id, p.Title.Season, p.Title.Episode), -1) < p.UpdatedAt).ToArray();
        return new(Statuses.Select(s => new TrackingList(s.Key, s.Value, true, Unique(lists[s.Key]))).ToArray(),
            active, Unique(watched), activity ?? await Activities().ConfigureAwait(false), hidden);
    }
}
