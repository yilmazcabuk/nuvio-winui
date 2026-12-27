using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Nuvio.Application.Tracking;
using Nuvio.Domain.Tracking;

namespace Nuvio.Infrastructure.Tracking;

/// <summary>The host must disable redirects and cookies. Requests always use a fixed HTTPS provider origin.</summary>
public sealed partial class TrackingRemote(HttpClient client, TimeProvider? clock = null) : ITrackingRemote
{
    private long Now => (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();
    private static TrackingException Invalid() => new(TrackingFailure.InvalidResponse);
    private static TrackingException Rejected() => new(TrackingFailure.Rejected);
    private static string Origin(Tracker provider) => provider switch
    {
        Tracker.Trakt => "https://api.trakt.tv",
        Tracker.Simkl => "https://api.simkl.com",
        Tracker.MdbList => "https://api.mdblist.com",
        _ => throw Invalid()
    };

    private sealed record Reply(JsonElement Body, int? Pages, string? Cursor, bool More);
    private static JsonElement Field(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) ? value : default;
    private static string? Text(JsonElement root, string name)
    {
        var value = Field(root, name);
        return value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.ToString() : null;
    }
    private static int? Number(JsonElement root, string name) => int.TryParse(Text(root, name), out var n) ? n : null;
    private static JsonElement.ArrayEnumerator Rows(JsonElement root) =>
        root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : throw Invalid();

    private Task<Reply> Get(TrackingAccount account, string path, CancellationToken ct) =>
        Request(account.Provider, account.ClientId, path, null, account.Access, ct);
    private Task<Reply> Post(TrackingAccount account, string path, object body, CancellationToken ct) =>
        Request(account.Provider, account.ClientId, path, body, account.Access, ct);

    private async Task<Reply> Request(Tracker provider, string id, string path, object? body, string? token,
        CancellationToken ct, bool polling = false)
    {
        var origin = Origin(provider);
        if (provider == Tracker.Simkl)
            path += (path.Contains('?') ? "&" : "?") + "client_id=" + Uri.EscapeDataString(id) + "&app-name=Nuvio&app-version=1.0";
        var url = new Uri(origin + path);
        if (url.GetLeftPart(UriPartial.Authority) != origin || !path.StartsWith('/') || path.StartsWith("//")) throw Invalid();
        using var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, url);
        if (body != null) request.Content = body is Dictionary<string, string> form
            ? new FormUrlEncodedContent(form) : JsonContent.Create(body);
        request.Headers.UserAgent.ParseAdd("Nuvio/1.0");
        request.Headers.Accept.Add(new("application/json"));
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (provider == Tracker.Trakt)
        {
            request.Headers.Add("trakt-api-key", id);
            request.Headers.Add("trakt-api-version", "2");
        }
        try
        {
            // ResponseHeadersRead ends HttpClient's own deadline before a stalled body has finished.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(client.Timeout);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status == 401) throw new TrackingException(TrackingFailure.Expired);
            if (status == 429)
            {
                var delay = response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 60;
                throw new TrackingException(TrackingFailure.RateLimited, (int)Math.Clamp(delay, 1, 86400));
            }
            if (status >= 500) throw new TrackingException(TrackingFailure.Unavailable);
            if (!response.IsSuccessStatusCode && !(polling && status == 400)) throw Rejected();
            if (response.Content.Headers.ContentLength > 8 * 1024 * 1024) throw Invalid();
            await response.Content.LoadIntoBufferAsync(8 * 1024 * 1024, deadline.Token).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(deadline.Token).ConfigureAwait(false);
            var result = bytes.Length == 0 ? default : JsonSerializer.Deserialize<JsonElement>(bytes);
            if (status == 400)
            {
                var error = Text(result, "error");
                if (error == "slow_down") throw new TrackingException(TrackingFailure.RateLimited, 5);
                if (error != "authorization_pending" && !(provider == Tracker.Trakt && error == null)) throw Rejected();
                return new(default, null, null, false);
            }
            string? Header(string name) => response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
            return new(result, int.TryParse(Header("X-Pagination-Page-Count"), out var pages) ? pages : null,
                Header("X-Next-Cursor"), string.Equals(Header("X-Has-More"), "true", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException) { throw Invalid(); }
        catch (Exception ex) when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        { throw new TrackingException(TrackingFailure.Unavailable); }
    }

    public Task<TrackingSnapshot> ReadAsync(TrackerState current, CancellationToken ct) => current.Provider switch
    {
        Tracker.Trakt => TraktAsync(current, ct),
        Tracker.Simkl => SimklAsync(current, ct),
        Tracker.MdbList => MdbListAsync(current, ct),
        _ => throw Invalid()
    };
}
