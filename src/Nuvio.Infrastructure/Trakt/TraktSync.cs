using System.Text.Json;
using Nuvio.Domain.Tracking;

namespace Nuvio.Infrastructure.Tracking;

public sealed partial class TrackingRemote
{
    private async Task<TrackingSnapshot> TraktAsync(TrackerState previous, CancellationToken ct)
    {
        var account = previous.Account;
        var lists = new List<TrackingList>();
        async Task AddList(string id, string name, string movies, string shows)
        {
            if (previous.HiddenLists.Contains(id))
            {
                lists.Add(new(id, name, true, []));
                return;
            }
            var films = await TraktPages(account, movies + "?extended=full,images", ct).ConfigureAwait(false);
            var series = await TraktPages(account, shows + "?extended=full,images", ct).ConfigureAwait(false);
            lists.Add(new(id, name, true, Unique(films.Concat(series).Select(Item))));
        }

        await AddList("watchlist", "Watchlist", "/users/me/watchlist/movies/rank", "/users/me/watchlist/shows/rank");
        var personal = await Get(account, "/users/me/lists", ct).ConfigureAwait(false);
        foreach (var row in Rows(personal.Body))
        {
            if (lists.Count > 100) throw Invalid();
            var id = ListId(Text(Field(row, "ids"), "trakt"));
            var path = "/users/me/lists/" + id + "/items/";
            await AddList(id, Label(row), path + "movie", path + "show");
        }
        var history = await TraktPages(account, "/sync/history/movies", ct).ConfigureAwait(false);
        history.AddRange(await TraktPages(account, "/sync/history/episodes", ct).ConfigureAwait(false));
        var watched = Unique(history.Select(Item));
        var hidden = Unique((await TraktPages(account, "/users/hidden/dropped?type=show", ct).ConfigureAwait(false)).Select(Item));
        var hiddenShows = hidden.Select(t => t.Id).ToHashSet();
        var active = new List<TrackingPosition>();
        foreach (var type in new[] { "movies", "episodes" })
            active.AddRange(Playback((await Get(account, "/sync/playback/" + type, ct).ConfigureAwait(false)).Body)
                .Where(p => !p.Title.Series || !hiddenShows.Contains(p.Title.Id)));
        return new(lists.ToArray(), active.OrderByDescending(p => p.UpdatedAt).ToArray(), watched, Hidden: hidden);
    }

    private async Task<List<JsonElement>> TraktPages(TrackingAccount account, string path, CancellationToken ct)
    {
        var result = new List<JsonElement>();
        for (var page = 1; page <= 100; page++)
        {
            var reply = await Get(account, path + (path.Contains('?') ? "&" : "?") + $"page={page}&limit=100", ct)
                .ConfigureAwait(false);
            var count = Rows(reply.Body).Count();
            result.AddRange(Rows(reply.Body));
            if (reply.Pages is { } pages ? page >= pages : count < 100) return result;
            if (count == 0) throw Invalid();
        }
        throw Invalid();
    }
}
