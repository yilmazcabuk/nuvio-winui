using System.Net.Http.Headers;
using System.Text.Json;
using Nuvio.Application.Cloud;
using Nuvio.Domain.Cloud;
using Nuvio.Domain.Library;
using Nuvio.Infrastructure.Streams;

namespace Nuvio.Infrastructure.Cloud;

internal sealed partial class CloudRemote(HttpMessageHandler? handler, TimeProvider clock) : ICloudRemote
{
    private readonly HttpClient client = new(handler ?? new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false
    })
    { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 16 * 1024 * 1024 };

    private static CloudException Invalid() => new("The provider returned an unexpected response.");
    private static string Query(string value) => Uri.EscapeDataString(value);
    private static JsonElement Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var next) ? next : default;
    private static string? Text(JsonElement element, string name)
    {
        var value = Field(element, name);
        return value.ValueKind is JsonValueKind.String or JsonValueKind.Number &&
            !string.IsNullOrWhiteSpace(value.ToString()) ? value.ToString() : null;
    }
    private static long? Size(JsonElement file) => long.TryParse(Text(file, "size"), out var size) && size > 0 ? size : null;
    private static string Name(string value) => value.Replace('\\', '/').Split('/')[^1].Trim();
    private static bool Video(string name, string? mime) => LocalVideo.Supports(Path.GetExtension(name)) ||
        mime?.StartsWith("video/", StringComparison.OrdinalIgnoreCase) == true;
    private static JsonElement.ArrayEnumerator Rows(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : throw Invalid();

    private async Task<JsonElement> SendAsync(CloudProvider provider, string path, CancellationToken ct,
        string? token = null, HttpContent? body = null, bool polling = false)
    {
        var origin = provider switch
        {
            CloudProvider.Torbox => "https://api.torbox.app/v1/api",
            CloudProvider.Premiumize => "https://www.premiumize.me",
            _ => throw Invalid()
        };
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, origin + path)
        { Content = body };
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new("application/json"));
        using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
        if ((int)response.StatusCode is 401 or 403)
            throw new CloudException("Access was denied. Reconnect this provider.");
        if ((int)response.StatusCode == 429) throw new CloudException("The provider is busy. Try again later.");
        if (polling && (int)response.StatusCode is 404 or 409 or 425) return default;
        if (!response.IsSuccessStatusCode && !(polling && (int)response.StatusCode == 400))
            throw new CloudException("The provider could not complete this request.");
        var payload = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        var json = JsonSerializer.Deserialize<JsonElement>(payload);
        if (json.ValueKind != JsonValueKind.Object) throw Invalid();
        if (polling) return json;
        if (provider == CloudProvider.Torbox)
        {
            if (Field(json, "success").ValueKind == JsonValueKind.False) throw Invalid();
            return Field(json, "data");
        }
        if (path != "/token" && Text(json, "status") != "success") throw Invalid();
        return json;
    }

    private Task<JsonElement> Request(CloudAccount account, string path, CancellationToken ct, HttpContent? body = null) =>
        SendAsync(account.Provider, path, ct, account.Token, body);

    public async Task ValidateAsync(CloudAccount account, CancellationToken ct)
    {
        var reply = await Request(account, account.Provider == CloudProvider.Torbox ? "/user/me" : "/api/account/info", ct)
            .ConfigureAwait(false);
        if (reply.ValueKind != JsonValueKind.Object) throw Invalid();
    }

    public async Task<CloudFile[]> ListAsync(CloudAccount account, CancellationToken ct)
    {
        if (account.Provider == CloudProvider.Premiumize)
        {
            var list = await Request(account, "/api/item/listall", ct).ConfigureAwait(false);
            var files = new List<CloudFile>();
            foreach (var item in Rows(Field(list, "files")))
            {
                var id = Text(item, "id");
                var path = (Text(item, "path") ?? "").Trim('/');
                var name = Name(Text(item, "name") ?? path);
                if (id == null || name == "" || !Video(name, Text(item, "mime_type"))) continue;
                var top = path.IndexOf('/') is var split && split > 0 ? path[..split] : null;
                files.Add(new(account.Provider, CloudKind.File, top == null ? $"file:{id}" : $"folder:{top}", id,
                    top ?? name, name, Size(item)));
            }
            return files.OrderBy(f => f.Collection, StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        var groups = await Task.WhenAll(new[] { CloudKind.Torrent, CloudKind.Usenet, CloudKind.WebDownload }
            .Select(kind => TorboxAsync(account, kind, ct))).ConfigureAwait(false);
        return groups.SelectMany(files => files).ToArray();
    }

    private static (string Collection, string Key) Route(CloudKind kind) => kind switch
    {
        CloudKind.Torrent => ("torrents", "torrent_id"),
        CloudKind.Usenet => ("usenet", "usenet_id"),
        CloudKind.WebDownload => ("webdl", "web_id"),
        _ => throw Invalid()
    };

    private async Task<List<CloudFile>> TorboxAsync(CloudAccount account, CloudKind kind, CancellationToken ct)
    {
        var (collection, _) = Route(kind);
        var files = new List<CloudFile>();
        var seen = new HashSet<string>();
        for (var offset = 0; offset < 10000; offset += 100)
        {
            var page = await Request(account, $"/{collection}/mylist?offset={offset}&limit=100", ct).ConfigureAwait(false);
            var before = seen.Count;
            foreach (var row in Rows(page))
            {
                var id = Text(row, "id") ?? Text(row, "hash");
                if (id != null && seen.Add(id)) files.AddRange(TorboxFiles(kind, id, row));
            }
            if (page.GetArrayLength() < 100 || before == seen.Count) return files;
        }
        throw new CloudException("This library exceeds the supported page limit.");
    }

    private static IEnumerable<CloudFile> TorboxFiles(CloudKind kind, string id, JsonElement row)
    {
        var list = Field(row, "files");
        if (list.ValueKind != JsonValueKind.Array) yield break;
        foreach (var file in list.EnumerateArray())
        {
            var key = Text(file, "id");
            var name = Name(Text(file, "short_name") ?? Text(file, "name") ?? Text(file, "absolute_path") ?? "");
            if (key == null || name == "" || !Video(name, Text(file, "mimetype") ?? Text(file, "mime_type"))) continue;
            yield return new(CloudProvider.Torbox, kind, id, key, Text(row, "name") ?? name, name, Size(file));
        }
    }

    public async Task<string> ResolveAsync(CloudAccount account, CloudFile file, CancellationToken ct)
    {
        string? link;
        if (account.Provider == CloudProvider.Torbox)
        {
            var (collection, key) = Route(file.Kind);
            var data = await Request(account,
                $"/{collection}/requestdl?token={Query(account.Token)}&{key}={Query(file.ItemId)}&file_id={Query(file.FileId)}&zip_link=false",
                ct).ConfigureAwait(false);
            link = data.ValueKind == JsonValueKind.String ? data.GetString() : null;
        }
        else if (file.Kind == CloudKind.Cached)
        {
            var files = await DirectFilesAsync(account, file.ItemId, ct).ConfigureAwait(false);
            link = files.FirstOrDefault(entry => entry.File.FileId == file.FileId).Url;
        }
        else
        {
            var details = await Request(account, "/api/item/details?id=" + Query(file.FileId), ct).ConfigureAwait(false);
            link = Text(details, "link");
        }
        return AddonStreamProvider.TryGetDirectUrl(link, out var url) && url.StartsWith("https://", StringComparison.Ordinal)
            ? url : throw new CloudException("The media link is unavailable. Refresh the provider and try again.");
    }

    public void Dispose() => client.Dispose();
}
