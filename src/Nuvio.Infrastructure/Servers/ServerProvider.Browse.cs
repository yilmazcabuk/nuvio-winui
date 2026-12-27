using System.Globalization;
using System.Text.Json;
using Nuvio.Application.Servers;
using Nuvio.Domain.Servers;

namespace Nuvio.Infrastructure.Servers;

public sealed partial class ServerProvider
{
    private const int PageSize = 80;

    public Task SetPlayedAsync(ServerConnection server, string episodeId, bool played, CancellationToken ct)
    {
        string path = server.Identity.Kind switch
        {
            ServerKind.Jellyfin => $"/UserPlayedItems/{Segment(episodeId)}?userId={Segment(server.UserId)}",
            ServerKind.Emby => $"/Users/{Segment(server.UserId)}/PlayedItems/{Segment(episodeId)}",
            _ => throw new ServerException(ServerFailure.Unsupported)
        };
        return CallAsync(server, path, ct, method: played ? HttpMethod.Post : HttpMethod.Delete, ignoreResult: true);
    }

    public Task<ServerPage> BrowseAsync(ServerConnection server, ServerItem? parent, string? cursor, CancellationToken ct)
    {
        if (parent?.Playable == true) throw Invalid();
        if (server.Identity.Kind == ServerKind.Silo) return SiloPageAsync(server, parent, cursor, ct);
        int offset = 0;
        if (cursor != null && (!int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out offset) ||
            offset > 1_000_000)) throw Invalid();
        return server.Identity.Kind == ServerKind.Plex
            ? PlexPageAsync(server, parent, offset, ct)
            : MediaBrowserPageAsync(server, parent, offset, ct);
    }

    private static ServerPage Page(ServerItem[] items, int offset, int? total, int received)
    {
        var next = offset + received;
        var more = total.HasValue ? next < total : received == PageSize;
        return new(items, received > 0 && more ? next.ToString(CultureInfo.InvariantCulture) : null);
    }

    private async Task<ServerPage> MediaBrowserPageAsync(ServerConnection server, ServerItem? parent, int offset, CancellationToken ct)
    {
        var user = Segment(server.UserId);
        var path = parent switch
        {
            null => $"/Users/{user}/Views",
            { Kind: ServerItemKind.Library } => $"/Users/{user}/Items?ParentId={Segment(parent.Id)}&Recursive=true" +
                $"&IncludeItemTypes=Movie,Series&SortBy=SortName&StartIndex={offset}&Limit={PageSize}",
            { Kind: ServerItemKind.Series } => $"/Shows/{Segment(parent.Id)}/Episodes?UserId={user}&StartIndex={offset}&Limit={PageSize}",
            _ => throw Invalid()
        };
        var json = await CallAsync(server, path, ct).ConfigureAwait(false);
        var rows = Rows(json, "Items").ToArray();
        var items = new List<ServerItem>();
        foreach (var row in rows)
        {
            if (Text(row, "Id") is not { } id || Label(row, "Name") is not { } name) continue;
            if (parent == null)
            {
                if (Text(row, "CollectionType")?.ToLowerInvariant() is null or "movies" or "tvshows" or "mixed")
                    items.Add(new(id, name, ServerItemKind.Library));
                continue;
            }
            ServerItemKind? kind = Text(row, "Type")?.ToLowerInvariant() switch
            {
                "movie" => ServerItemKind.Movie,
                "series" => ServerItemKind.Series,
                "episode" => ServerItemKind.Episode,
                _ => null
            };
            if (kind != null && Value(row, "IsMissing").ValueKind != JsonValueKind.True)
                items.Add(new(id, name, kind.Value, Number(row, "ParentIndexNumber"), Number(row, "IndexNumber"))
                {
                    Year = Label(row, "ProductionYear"),
                    ParentId = kind == ServerItemKind.Episode ? parent.Id : null,
                    Played = Value(Value(row, "UserData"), "Played").ValueKind == JsonValueKind.True
                });
        }
        return parent == null ? new(items.ToArray()) : Page(items.ToArray(), offset, Number(json, "TotalRecordCount"), rows.Length);
    }

    private async Task<ServerPage> PlexPageAsync(ServerConnection server, ServerItem? parent, int offset, CancellationToken ct)
    {
        string path = parent switch
        {
            null => "/library/sections",
            { Kind: ServerItemKind.Library } => $"/library/sections/{Segment(parent.Id)}/all",
            { Kind: ServerItemKind.Series or ServerItemKind.Season } => $"/library/metadata/{Segment(parent.Id)}/children",
            _ => throw Invalid()
        };
        if (parent != null) path += $"?X-Plex-Container-Start={offset}&X-Plex-Container-Size={PageSize}";
        var container = Value(await CallAsync(server, path, ct).ConfigureAwait(false), "MediaContainer");
        var rows = Rows(container, parent == null ? "Directory" : "Metadata", optional: Number(container, "size") == 0).ToArray();
        var results = new List<ServerItem>();
        foreach (var row in rows)
        {
            if (Text(row, parent == null ? "key" : "ratingKey") is not { } id || Label(row, "title") is not { } name) continue;
            ServerItemKind? kind = Text(row, "type") switch
            {
                "movie" => ServerItemKind.Movie,
                "show" => ServerItemKind.Series,
                "season" => ServerItemKind.Season,
                "episode" => ServerItemKind.Episode,
                _ => null
            };
            if (kind != null)
                results.Add(new(id, name, parent == null ? ServerItemKind.Library : kind.Value,
                    Number(row, "parentIndex"), Number(row, "index")) { Year = Label(row, "year") });
        }
        return parent == null ? new(results.ToArray()) :
            Page(results.ToArray(), offset, Number(container, "totalSize"), rows.Length);
    }

    private async Task<ServerPage> SiloPageAsync(ServerConnection server, ServerItem? parent, string? cursor, CancellationToken ct)
    {
        string path = parent switch
        {
            null => "/api/v2/user/libraries",
            { Kind: ServerItemKind.Library } => $"/api/v2/catalog?source=query&library_id={Segment(parent.Id)}&sort=title&limit={PageSize}" +
                (parent.Category is "movie" or "series" ? $"&type={parent.Category}" : "") +
                (cursor == null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)),
            { Kind: ServerItemKind.Series } => $"/api/v2/catalog/series/{Segment(parent.Id)}/seasons",
            { Kind: ServerItemKind.Season, ParentId: { } series, Season: >= 0 } =>
                $"/api/v2/catalog/series/{Segment(series)}/seasons/{parent.Season}/episodes",
            _ => throw Invalid()
        };
        var response = await CallAsync(server, path, ct).ConfigureAwait(false);
        var results = new List<ServerItem>();
        foreach (var row in Rows(response, "items"))
        {
            if (parent == null)
            {
                if (Text(row, "id") is { } library && Label(row, "name") is { } label)
                    results.Add(new(library, label, ServerItemKind.Library) { Category = Text(row, "type")?.ToLowerInvariant() });
                continue;
            }
            if (parent.Kind == ServerItemKind.Series)
            {
                if (Number(row, "season_number") is { } season)
                    results.Add(new(season.ToString(CultureInfo.InvariantCulture), season == 0 ? "Specials" : $"Season {season}",
                        ServerItemKind.Season, season) { ParentId = parent.Id });
                continue;
            }
            if (Text(row, "content_id") is not { } id || Label(row, "title") is not { } name) continue;
            ServerItemKind? kind = parent.Kind == ServerItemKind.Season ? ServerItemKind.Episode :
                Text(row, "type")?.ToLowerInvariant() switch
                {
                    "series" or "show" or "tv" => ServerItemKind.Series, "movie" => ServerItemKind.Movie, _ => null
                };
            if (kind != null)
                results.Add(new(id, name, kind.Value, Number(row, "season_number"), Number(row, "episode_number"))
                    { Year = Label(row, "year") });
        }
        var page = Value(response, "page");
        return new(results.ToArray(), Value(page, "has_more").ValueKind == JsonValueKind.True &&
            Text(page, "next_cursor") is { Length: <= 4096 } next && next != cursor ? next : null);
    }
}
