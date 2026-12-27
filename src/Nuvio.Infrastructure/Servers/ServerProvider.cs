using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Nuvio.Application.Servers;
using Nuvio.Domain.Servers;

namespace Nuvio.Infrastructure.Servers;

/// <summary>Requests are pinned to the server entered by the user. No ambient credentials or redirects.</summary>
public sealed partial class ServerProvider : IServerProvider
{
    private static readonly HttpClient Shared = new(new HttpClientHandler
    {
        UseCookies = false, AllowAutoRedirect = false, UseDefaultCredentials = false
    }) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
    private readonly HttpClient client;

    public ServerProvider() : this(Shared) { }
    public ServerProvider(HttpClient client) => this.client = client;

    private static ServerException Invalid() => new(ServerFailure.Malformed);
    private static string Segment(string value) =>
        string.IsNullOrWhiteSpace(value) || value.Length > 1024 || value is "." or ".." ||
        value.Any(char.IsControl) || value.IndexOfAny(['/', '\\', '?', '#', '%']) >= 0
            ? throw Invalid() : Uri.EscapeDataString(value);

    private static string Address(string raw)
    {
        if (raw.Length > 2048 || raw.IndexOfAny(['@', '?', '#', '\\']) >= 0 || raw.Any(char.IsControl) ||
            !Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Host.Length == 0 ||
            !raw.StartsWith(uri.Scheme + "://", StringComparison.OrdinalIgnoreCase) ||
            !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback))
            throw new ServerException(ServerFailure.InvalidAddress);
        return uri.AbsoluteUri.TrimEnd('/');
    }

    private static string Token(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 8192 || text.Any(c => c < '!' || c > '~' || c is '"' or '\\'))
            throw Invalid();
        return text;
    }

    private static JsonElement Value(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;
    private static string? Text(JsonElement item, string name) =>
        Value(item, name) is { ValueKind: JsonValueKind.String or JsonValueKind.Number } value &&
        !string.IsNullOrWhiteSpace(value.ToString()) ? value.ToString() : null;
    private static string? Label(JsonElement item, string name) =>
        Text(item, name) is { Length: <= 512 } value && !value.Contains("://") && !value.Any(char.IsControl) ? value : null;
    private static string Required(JsonElement item, string name) => Text(item, name) ?? throw Invalid();
    private static int? Number(JsonElement item, string name) => int.TryParse(Text(item, name), out int n) ? n : null;
    private static IEnumerable<JsonElement> Rows(JsonElement item, string name, bool optional = false)
    {
        var rows = Value(item, name);
        if (optional && rows.ValueKind == JsonValueKind.Undefined && item.ValueKind == JsonValueKind.Object) return [];
        if (rows.ValueKind != JsonValueKind.Array) throw Invalid();
        return rows.EnumerateArray();
    }

    private static HttpRequestMessage Request(ServerConnection server, HttpMethod method, string path)
    {
        var origin = Address(server.Identity.Address);
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) ||
            path.IndexOfAny(['#', '\\']) >= 0 || path.Any(char.IsControl) ||
            !Uri.TryCreate(origin + path, UriKind.Absolute, out var uri) ||
            !uri.AbsoluteUri.StartsWith(origin + "/", StringComparison.Ordinal)) throw Invalid();
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Accept.ParseAdd("application/json");
        string device = Token(server.DeviceId);
        string? token = server.Access.Length == 0 ? null : Token(server.Access);
        switch (server.Identity.Kind)
        {
            case ServerKind.Plex:
                request.Headers.Add("X-Plex-Product", "Nuvio");
                request.Headers.Add("X-Plex-Version", "1.0");
                request.Headers.Add("X-Plex-Client-Identifier", device);
                if (token != null) request.Headers.Add("X-Plex-Token", token);
                break;
            case ServerKind.Silo:
                request.Headers.Add("X-Device-ID", device);
                request.Headers.Add("X-Silo-Device-Id", device);
                request.Headers.Add("X-Client-Name", "Nuvio");
                request.Headers.Add("X-Client-Version", "1.0");
                if (token != null) request.Headers.Authorization = new("Bearer", token);
                if (server.UserId.Length > 0) request.Headers.Add("X-Profile-Id", Token(server.UserId));
                if (server.ProfileToken != null) request.Headers.Add("X-Profile-Token", Token(server.ProfileToken));
                break;
            default:
                string header = server.Identity.Kind == ServerKind.Emby ? "X-Emby-Authorization" : "Authorization";
                string identity = $"MediaBrowser Client=\"Nuvio\", Device=\"Windows\", DeviceId=\"{device}\", Version=\"1.0\"";
                request.Headers.Add(header, token == null ? identity : $"{identity}, Token=\"{token}\"");
                break;
        }
        return request;
    }

    private async Task<JsonElement> CallAsync(ServerConnection server, string path, CancellationToken ct,
        object? body = null, HttpMethod? method = null, bool ignoreResult = false)
    {
        using var request = Request(server, method ?? (body == null ? HttpMethod.Get : HttpMethod.Post), path);
        if (body != null) request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Default);
        try
        {
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            if (server.Identity.Kind == ServerKind.Silo)
            {
                if (path == "/api/v2/auth/refresh" && response.StatusCode is HttpStatusCode.BadRequest or
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                    throw new ServerException(ServerFailure.Expired);
                if (response.StatusCode == HttpStatusCode.Unauthorized && server.UserId.Length > 0)
                {
                    var error = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                    if (ProfileVerificationRequired(error)) throw new ServerException(ServerFailure.Profile);
                }
            }
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new ServerException(server.Access.Length > 0 ? ServerFailure.Expired : ServerFailure.Rejected);
            if (response.StatusCode == HttpStatusCode.Forbidden) throw new ServerException(ServerFailure.Rejected);
            if (!response.IsSuccessStatusCode) throw new ServerException(ServerFailure.Offline);
            if (ignoreResult) return default;
            var data = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 40, AllowDuplicateProperties = false });
            return doc.RootElement.Clone();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ServerException(ServerFailure.Offline); }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new ServerException(ServerFailure.Offline); }
        catch (JsonException) { throw Invalid(); }
    }

    private static bool ProfileVerificationRequired(byte[] error)
    {
        try
        {
            using var json = JsonDocument.Parse(error);
            return Text(json.RootElement, "type")?.Split('/').Last() == "profile_verification_required";
        }
        catch (JsonException) { return false; }
    }

    public async Task<ServerConnection> ConnectAsync(ServerLogin login, DateTimeOffset now, CancellationToken ct)
    {
        var address = Address(login.Address);
        if (login.Kind == ServerKind.Emby && !address.EndsWith("/emby", StringComparison.OrdinalIgnoreCase)) address += "/emby";
        string host = new Uri(address).Host;
        var identity = new ServerIdentity(Guid.NewGuid(), login.Kind, address, host, login.Username);
        var server = new ServerConnection(identity, Guid.NewGuid().ToString("N"), "", "");
        switch (login.Kind)
        {
            case ServerKind.Plex:
                server = server with { Access = Token(login.Secret.Trim()) };
                var plex = Value(await CallAsync(server, "/", ct).ConfigureAwait(false), "MediaContainer");
                string machine = Required(plex, "machineIdentifier");
                await CallAsync(server, "/library/sections", ct).ConfigureAwait(false);
                return server with
                {
                    Identity = identity with { Name = Label(plex, "friendlyName") ?? host, Account = "Plex" },
                    ServerId = machine, UserId = Text(plex, "myPlexUsername") ?? machine
                };
            case ServerKind.Silo:
                return await SiloLoginAsync(server, login, now, ct).ConfigureAwait(false);
            case ServerKind.Jellyfin:
            case ServerKind.Emby:
                var info = await CallAsync(server, "/System/Info/Public", ct).ConfigureAwait(false);
                var serverId = Required(info, "Id");
                if (Text(info, "ProductName") is { } product &&
                    product.Contains("Jellyfin", StringComparison.OrdinalIgnoreCase) != (login.Kind == ServerKind.Jellyfin))
                    throw Invalid();
                var auth = await CallAsync(server, "/Users/AuthenticateByName", ct,
                    new { Username = login.Username, Pw = login.Secret }).ConfigureAwait(false);
                if (Text(auth, "ServerId") is { } id && id != serverId) throw Invalid();
                var user = Value(auth, "User");
                return server with
                {
                    Identity = identity with { Name = Label(info, "ServerName") ?? host, Account = Label(user, "Name") ?? login.Username },
                    UserId = Required(user, "Id"), ServerId = serverId, Access = Token(Text(auth, "AccessToken"))
                };
            default: throw Invalid();
        }
    }
}
