using System.Text.Json;
using Nuvio.Application.Tracking;
using Nuvio.Domain.Tracking;

namespace Nuvio.Infrastructure.Tracking;

public sealed partial class TrackingRemote
{
    private static string Credential(string? value) =>
        value is { Length: > 0 and <= 4096 } && value.All(c => c is >= '!' and <= '~') ? value : throw Invalid();

    public async Task<TrackingChallenge> BeginAsync(Tracker provider, string clientId, string secret, CancellationToken ct)
    {
        Credential(clientId);
        if (provider == Tracker.Trakt) Credential(secret);
        else secret = "";
        var page = provider switch
        {
            Tracker.Trakt => await Request(provider, clientId, "/oauth/device/code", new { client_id = clientId }, null, ct),
            Tracker.Simkl => await Request(provider, clientId, "/oauth/pin", null, null, ct),
            Tracker.MdbList => await Request(provider, clientId, "/oauth/device-authorization/",
                new Dictionary<string, string> { ["client_id"] = clientId, ["scope"] = "write" }, null, ct),
            _ => throw Invalid()
        };
        var data = page.Body;
        var code = Credential(Text(data, "user_code"));
        if (code.Length > 64 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw Invalid();
        if (provider == Tracker.Simkl && Text(data, "result") != "OK") throw Invalid();
        var device = provider == Tracker.Simkl ? code : Credential(Text(data, "device_code"));
        var url = provider == Tracker.Trakt ? "https://trakt.tv/activate" :
            Text(data, "verification_uri") ?? Text(data, "verification_url");
        var host = provider switch { Tracker.Trakt => "trakt.tv", Tracker.Simkl => "simkl.com", _ => "mdblist.com" };
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != host ||
            uri.UserInfo.Length > 0 || !uri.IsDefaultPort || uri.AbsoluteUri.Length > 256) throw Invalid();
        var expires = Number(data, "expires_in") ?? (provider == Tracker.Simkl ? 900 : 0);
        if (expires is <= 0 or > 3600) throw Invalid();
        return new(provider, clientId, secret, device, code, uri.AbsoluteUri, Now + expires * 1000L,
            Math.Clamp(Number(data, "interval") ?? 5, 1, 60));
    }

    public async Task<TrackingAccount?> PollAsync(TrackingChallenge challenge, CancellationToken ct)
    {
        var id = challenge.ClientId;
        var provider = challenge.Provider;
        var code = challenge.DeviceCode;
        if (Now >= challenge.ExpiresAt) throw new TrackingException(TrackingFailure.Expired);
        var response = provider switch
        {
            Tracker.Trakt => await Request(provider, id, "/oauth/device/token",
                new { code, client_id = id, client_secret = challenge.Secret }, null, ct, true),
            Tracker.Simkl => await Request(provider, id, "/oauth/pin/" + Uri.EscapeDataString(code), null, null, ct),
            Tracker.MdbList => await Request(provider, id, "/oauth/token/", new Dictionary<string, string>
            {
                ["client_id"] = id, ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["device_code"] = code, ["scope"] = "write"
            }, null, ct, true),
            _ => throw Invalid()
        };
        if (response.Body.ValueKind == JsonValueKind.Undefined) return null;
        if (provider == Tracker.Simkl)
        {
            if (Text(response.Body, "device_code") != null) throw new TrackingException(TrackingFailure.Expired);
            if (Text(response.Body, "result") == "KO") return null;
            if (Text(response.Body, "result") != "OK") throw Invalid();
        }
        var account = Tokens(new(provider, id, challenge.Secret, "", "", 0, "", ""), response.Body);
        var details = (await Get(account, provider == Tracker.MdbList ? "/user" : "/users/settings", ct)).Body;
        var user = Field(details, "user");
        var subject = provider switch
        {
            Tracker.Trakt => Text(Field(user, "ids"), "slug") ?? Text(user, "username"),
            Tracker.Simkl => Text(Field(details, "account"), "id"),
            _ => Text(details, "user_id")
        };
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 160 ||
            provider != Tracker.Trakt && (!long.TryParse(subject, out var numeric) || numeric <= 0)) throw Invalid();
        var name = Text(user, "username") ?? Text(user, "name") ?? Text(details, "username") ?? subject;
        if (name.Length > 128 || name.Any(char.IsControl)) throw Invalid();
        return account with { Subject = subject, Name = name };
    }

    private TrackingAccount Tokens(TrackingAccount previous, JsonElement response)
    {
        var token = Credential(Text(response, "access_token"));
        if (previous.Provider == Tracker.Simkl) return previous with { Access = token, ExpiresAt = long.MaxValue };
        var refresh = Credential(Text(response, "refresh_token") ?? previous.Refresh);
        var seconds = Number(response, "expires_in") ?? 0;
        if (!string.Equals(Text(response, "token_type"), "bearer", StringComparison.OrdinalIgnoreCase) ||
            seconds <= 0 || previous.Provider == Tracker.MdbList && Text(response, "scope") is { } scope &&
            !scope.Split(' ').Contains("write")) throw Invalid();
        return previous with { Access = token, Refresh = refresh, ExpiresAt = Now + 1000L * seconds };
    }

    public async Task<TrackingAccount> RenewAsync(TrackingAccount account, CancellationToken ct)
    {
        var id = account.ClientId;
        var reply = account.Provider switch
        {
            Tracker.Trakt => await Request(account.Provider, id, "/oauth/token", new
            {
                refresh_token = account.Refresh, client_id = id, client_secret = account.Secret,
                redirect_uri = "nuvio://auth/trakt", grant_type = "refresh_token"
            }, null, ct),
            Tracker.MdbList => await Request(account.Provider, id, "/oauth/token/", new Dictionary<string, string>
            {
                ["client_id"] = id, ["grant_type"] = "refresh_token", ["refresh_token"] = account.Refresh
            }, null, ct),
            _ => throw new TrackingException(TrackingFailure.Expired)
        };
        return Tokens(account, reply.Body);
    }

    public async Task RevokeAsync(TrackingAccount account, CancellationToken ct)
    {
        if (account.Provider == Tracker.Trakt)
            await Request(account.Provider, account.ClientId, "/oauth/revoke", new
            { token = account.Access, client_id = account.ClientId, client_secret = account.Secret }, null, ct);
        if (account.Provider == Tracker.MdbList)
            await Request(account.Provider, account.ClientId, "/oauth/revoke_token/", new Dictionary<string, string>
            { ["client_id"] = account.ClientId, ["token"] = account.Refresh, ["token_type_hint"] = "refresh_token" }, null, ct);
    }
}
