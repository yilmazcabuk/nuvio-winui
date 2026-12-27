using System.Net.Http.Json;
using System.Text.Json;
using Nuvio.Application.Cloud;
using Nuvio.Domain.Cloud;

namespace Nuvio.Infrastructure.Cloud;

internal sealed partial class CloudRemote
{
    public async Task<string> AuthorizeAsync(CloudProvider provider, string clientId, IProgress<DeviceCode> display,
        CancellationToken ct)
    {
        var torbox = provider == CloudProvider.Torbox;
        if (!torbox && (clientId.Length is 0 or > 256 || clientId.Any(char.IsControl)))
            throw new CloudException("Enter your registered Premiumize client ID.");
        var challenge = torbox
            ? await SendAsync(provider, "/user/auth/device/start?app=Nuvio", ct).ConfigureAwait(false)
            : await SendAsync(provider, "/token", ct, body: new FormUrlEncodedContent(new Dictionary<string, string>
            { ["response_type"] = "device_code", ["client_id"] = clientId })).ConfigureAwait(false);
        var secret = Text(challenge, "device_code") ?? throw Invalid();
        var code = Text(challenge, torbox ? "code" : "user_code") ?? throw Invalid();
        var url = Text(challenge, torbox ? "verification_url" : "verification_uri");
        var site = torbox ? "torbox.app" : "premiumize.me";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.UserInfo != "" || !uri.IsDefaultPort ||
            !(uri.IdnHost == site || uri.IdnHost.EndsWith("." + site, StringComparison.Ordinal)) ||
            code.Length > 64 || code.Any(char.IsControl)) throw Invalid();

        var now = clock.GetUtcNow();
        var expiry = now.AddMinutes(10);
        if (int.TryParse(Text(challenge, "expires_in"), out var lifetime))
            expiry = now.AddSeconds(Math.Clamp(lifetime, 0, 600));
        if (DateTimeOffset.TryParse(Text(challenge, "expires_at"), out var at) && at < expiry) expiry = at;
        var interval = int.TryParse(Text(challenge, "interval"), out var wait) ? Math.Clamp(wait, 1, 30) : 5;
        if (expiry > now) display.Report(new(code, uri.AbsoluteUri));
        while (clock.GetUtcNow().AddSeconds(interval) < expiry)
        {
            await Task.Delay(TimeSpan.FromSeconds(interval), clock, ct).ConfigureAwait(false);
            if (clock.GetUtcNow() >= expiry) break;
            var answer = torbox
                ? await SendAsync(provider, "/user/auth/device/token", ct,
                    body: JsonContent.Create(new { device_code = secret }), polling: true).ConfigureAwait(false)
                : await SendAsync(provider, "/token", ct, body: new FormUrlEncodedContent(new Dictionary<string, string>
                { ["grant_type"] = "device_code", ["code"] = secret, ["client_id"] = clientId }),
                    polling: true).ConfigureAwait(false);
            if (answer.ValueKind == JsonValueKind.Undefined) continue;
            if (Text(torbox ? Field(answer, "data") : answer, "access_token") is { } token) return token;
            var error = Text(answer, "error")?.ToLowerInvariant();
            if (error == "slow_down") interval = Math.Min(30, interval + 5);
            if (error is "authorization_pending" or "slow_down") continue;
            if (torbox)
            {
                var detail = $"{error} {Text(answer, "detail")}".ToLowerInvariant();
                if (detail.Contains("pending") || detail.Contains("not authorized") || detail.Contains("not been used") ||
                    detail.Contains("not used yet") || detail.Contains("scan the code")) continue;
            }
            throw new CloudException("Authorization was declined or expired. Request another code.");
        }
        throw new CloudException("The code expired. Request another code.");
    }

    public async Task<bool> IsCachedAsync(CloudAccount account, string hash, CancellationToken ct)
    {
        if (account.Provider == CloudProvider.Torbox)
        {
            var files = await Request(account, "/torrents/checkcached?format=object", ct,
                JsonContent.Create(new { hashes = new[] { hash } })).ConfigureAwait(false);
            if (files.ValueKind != JsonValueKind.Object) throw Invalid();
            return files.EnumerateObject().Any(entry => string.Equals(hash, entry.Name, StringComparison.OrdinalIgnoreCase)
                && entry.Value.ValueKind == JsonValueKind.Object);
        }
        var result = await Request(account, "/api/cache/check", ct,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["items[]"] = hash })).ConfigureAwait(false);
        return Rows(Field(result, "response")).Single().ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Invalid()
        };
    }

    public async Task<CloudFile[]> CachedFilesAsync(CloudAccount account, string hash, CancellationToken ct)
    {
        if (account.Provider == CloudProvider.Premiumize)
            return (await DirectFilesAsync(account, hash, ct).ConfigureAwait(false)).Select(item => item.File).ToArray();

        var form = new MultipartFormDataContent
        {
            { new StringContent("magnet:?xt=urn:btih:" + hash), "magnet" },
            { new StringContent("true"), "add_only_if_cached" },
            { new StringContent("false"), "allow_zip" }
        };
        var created = await Request(account, "/torrents/createtorrent", ct, form).ConfigureAwait(false);
        var id = Text(created, "torrent_id") ?? Text(created, "id") ?? throw Invalid();
        var row = await Request(account, "/torrents/mylist?id=" + Query(id) + "&bypass_cache=true", ct)
            .ConfigureAwait(false);
        return TorboxFiles(CloudKind.Torrent, id, row).ToArray();
    }

    private async Task<(CloudFile File, string? Url)[]> DirectFilesAsync(CloudAccount account, string hash, CancellationToken ct)
    {
        var response = await Request(account, "/api/transfer/directdl", ct, new FormUrlEncodedContent(
            new Dictionary<string, string> { ["src"] = "magnet:?xt=urn:btih:" + hash })).ConfigureAwait(false);
        var files = new List<(CloudFile, string?)>();
        foreach (var row in Rows(Field(response, "content")))
        {
            var path = Text(row, "path");
            if (path == null || !Video(path, null) || Text(row, "link") is not { } url) continue;
            files.Add((new CloudFile(account.Provider, CloudKind.Cached, hash, path, "Cached video", Name(path), Size(row)), url));
        }
        return files.ToArray();
    }
}
