using System.Globalization;
using System.Text.Json;
using Nuvio.Domain.Tracking;

namespace Nuvio.Infrastructure.Tracking;

public sealed partial class TrackingRemote
{
    public async Task SendAsync(TrackingAccount account, TrackingEdit edit, CancellationToken ct)
    {
        var title = edit.Title;
        if (!title.ValidFor(account.Provider) || !Enum.IsDefined(edit.Action) ||
            !edit.IsList && title.Series != title.HasEpisode || !double.IsFinite(edit.Percent)) throw Rejected();
        var ids = new Dictionary<string, object>();
        if (title.Id.StartsWith("tt", StringComparison.Ordinal)) ids["imdb"] = title.Id;
        else
        {
            var parts = title.Id.Split(':');
            ids[parts[0]] = long.Parse(parts[1], CultureInfo.InvariantCulture);
        }
        var provider = account.Provider;
        if (edit.IsReport)
        {
            var body = new Dictionary<string, object> { ["progress"] = Math.Clamp(edit.Percent, 0, 100) };
            if (!title.Series) body["movie"] = new { ids };
            else if (provider == Tracker.MdbList) body["show"] = new { ids, season = title.Season, episode = title.Episode };
            else
            {
                body["show"] = new { ids };
                body["episode"] = new { season = title.Season, number = title.Episode };
            }
            await Post(account, "/scrobble/" + edit.Action.ToString().ToLowerInvariant(), body, ct).ConfigureAwait(false);
            return;
        }

        var item = new Dictionary<string, object> { ["ids"] = ids };
        var removing = edit.Action is TrackingAction.Remove or TrackingAction.Unwatch;
        string path;
        if (edit.IsList)
        {
            var list = edit.ListId;
            if (provider == Tracker.Simkl)
            {
                if (!Statuses.ContainsKey(list) || removing) throw Rejected();
                item["to"] = list;
                path = "/sync/add-to-list";
            }
            else if (provider == Tracker.Trakt)
                path = (list == "watchlist" ? "/sync/watchlist" : $"/users/me/lists/{ListId(list)}/items")
                    + (removing ? "/remove" : "");
            else
            {
                path = list == "watchlist" ? "/watchlist/items" :
                    list.StartsWith("list:", StringComparison.Ordinal) ? $"/lists/{ListId(list[5..])}/items" : throw Rejected();
                if (list != "watchlist") item = ids;
                path += removing ? "/remove" : "/add";
            }
        }
        else
        {
            path = (provider == Tracker.MdbList ? "/sync/watched" : "/sync/history") + (removing ? "/remove" : "");
            var watched = item;
            if (title.Series)
            {
                watched = new Dictionary<string, object> { ["number"] = title.Episode!.Value };
                item["seasons"] = new[] { new { number = title.Season, episodes = new[] { watched } } };
            }
            if (!removing)
                watched["watched_at"] = DateTimeOffset.FromUnixTimeMilliseconds(edit.CreatedAt).UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        }

        var group = title.Series ? "shows" : "movies";
        var response = await Post(account, path, new Dictionary<string, object> { [group] = new[] { item } }, ct);
        var result = response.Body;
        if (result.ValueKind != JsonValueKind.Object) throw Invalid();
        var errors = Field(result, "errors");
        if (errors.ValueKind != JsonValueKind.Undefined &&
            (errors.ValueKind != JsonValueKind.Array || errors.GetArrayLength() > 0)) throw Invalid();
        var target = title.HasEpisode ? "episodes" : group;
        int Count(string property)
        {
            var field = Field(result, property);
            int count = Field(field, target) is { ValueKind: JsonValueKind.Array } rows
                ? rows.GetArrayLength() : Number(field, target) ?? Number(result, property) ?? 0;
            return count >= 0 ? count : throw Invalid();
        }
        if (Count("not_found") > 0 && !removing) throw Rejected();
        if (edit.IsList && provider == Tracker.MdbList)
        {
            var total = removing ? (long)Count("removed") + Count("not_found") : (long)Count("added") + Count("existing");
            if (total != 1) throw Rejected();
            return;
        }
        if (edit.IsList && provider == Tracker.Simkl && Field(Field(result, "added"), group) is
            { ValueKind: JsonValueKind.Array } accepted &&
            (accepted.GetArrayLength() != 1 || Text(accepted[0], "to") != edit.ListId))
            throw Rejected();
        if (removing ? Count("deleted") + Count("removed") + Count("not_found") < 1 :
            Count("added") + Count("updated") + Count("existing") < 1) throw Rejected();
    }
}
