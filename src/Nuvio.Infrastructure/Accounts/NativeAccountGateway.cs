using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;

namespace Nuvio.Infrastructure.Accounts;

/// <summary>Requires a dedicated client with automatic redirects and cookies disabled.</summary>
public sealed partial class NativeAccountGateway(HttpClient client, ISessionStore? store = null,
    bool allowLegacy = false, TimeProvider? authClock = null) : IAccountGateway
{
    private readonly TimeProvider clock = authClock ?? TimeProvider.System;
    private const string DiscoveryPath = "/.well-known/nuvio";
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };
    private static readonly object Device = new { ClientName = "Nuvio", Platform = "Windows", DeviceName = "Windows" };

    private sealed record Discovery(
        int Version, string Service, bool SelfHosted, string BackendUrl, Capabilities Capabilities,
        string? ApiVersion = null, string? PublishableKey = null);
    private sealed record Capabilities(bool EmailPasswordAuth, bool TvLogin = false, bool SignupEnabled = false,
        bool WatchParty = false, bool VoiceChat = false);
    private sealed record User(string Id, string Email, bool IsAnonymous = false);
    private sealed record Tokens(string AccessToken, string RefreshToken, User User, long? ExpiresIn = null)
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public long IssuedAt { get; init; }
    }

    private Tokens ValidateTokens(Tokens tokens)
    {
        if (tokens.User.IsAnonymous || string.IsNullOrWhiteSpace(tokens.User.Id) ||
            string.IsNullOrWhiteSpace(tokens.User.Email) || string.IsNullOrWhiteSpace(tokens.RefreshToken) ||
            tokens.AccessToken.Length == 0 || tokens.AccessToken.Any(c => c < '!' || c > '~') || tokens.ExpiresIn <= 0)
            throw InvalidResponse();
        return tokens with { IssuedAt = clock.GetTimestamp() };
    }

    // Refresh on demand shortly before expiry, with a smaller margin for short-lived tokens.
    private bool DueForRenewal(Tokens tokens) => tokens.ExpiresIn is { } lifetime &&
        clock.GetElapsedTime(tokens.IssuedAt).TotalSeconds >= lifetime - Math.Min(30, lifetime / 10d);
    private sealed record Challenge(string Code, string DeviceNonce, int PollIntervalSeconds, DateTimeOffset ExpiresAt);
    private sealed record LinkStatus(string Status, DateTimeOffset ExpiresAt, int PollIntervalSeconds);
    private sealed class TokenExpiredException : Exception;
    private sealed class RefreshRejectedException : Exception;

    private static AccountException InvalidResponse() => new("The server returned an invalid response.");

    private static string BaseAddress(string value, bool input)
    {
        var address = value.Trim();
        if (input && !address.Contains("://")) address = "https://" + address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            uri.Host.Length == 0 || uri.UserInfo.Length != 0 || address.Contains('@') ||
            address.IndexOfAny(['?', '#', '\\']) >= 0 || address.Any(char.IsWhiteSpace) ||
            !(uri.Scheme == Uri.UriSchemeHttps ||
              (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback &&
               (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 || uri.Host == "localhost"))))
            throw new AccountException("Enter an HTTPS server address or a local loopback address.");

        var result = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        if (input && result.EndsWith(DiscoveryPath, StringComparison.Ordinal))
            result = result[..^DiscoveryPath.Length].TrimEnd('/');
        return result;
    }

    // Only native endpoints may receive a saved refresh token, even when discovery changes.
    private async Task<Endpoint> DiscoverEndpointAsync(string server, CancellationToken ct) =>
        await DiscoverAsync(server, ct).ConfigureAwait(false) as Endpoint ??
            throw new AccountException("Saved sign-ins require the native Nuvio API.");

    public async Task<IAccountEndpoint> DiscoverAsync(string server, CancellationToken ct)
    {
        var address = BaseAddress(server, input: true);
        var info = await RequestAsync<Discovery>(address + DiscoveryPath, null, null, ct).ConfigureAwait(false);
        if (!info.SelfHosted || !info.Service.Equals("nuvio", StringComparison.OrdinalIgnoreCase))
            throw new AccountException("This server does not support the native Nuvio API.");
        // Discovery must never direct a password, PIN or token to a different destination.
        if (BaseAddress(info.BackendUrl, input: false) != address)
            throw new AccountException("The server advertised a different address. Check the server URL.");
        if (info.Version == 2 && info.ApiVersion == "v1") return new Endpoint(this, address, info.Capabilities);
        if (allowLegacy && info.Version == 1 && info.Capabilities.EmailPasswordAuth &&
            new Uri(address).IdnHost.TrimEnd('.') != "api.nuvio.tv" && IsPublicKey(info.PublishableKey))
            return new LegacyEndpoint(this, address, info.PublishableKey!);
        throw new AccountException("This server does not support a compatible Nuvio API.");
    }

    private sealed record SyncWrite(Guid? ProfileId, EntityTagHeaderValue? IfMatch);

    private async Task<T> RequestAsync<T>(string address, object? body, string? bearer, CancellationToken ct,
        HttpMethod? method = null, string? publicKey = null, SyncWrite? write = null)
    {
        ct.ThrowIfCancellationRequested();
        using var request = new HttpRequestMessage(method ?? (body == null ? HttpMethod.Get : HttpMethod.Post), address);
        if (body != null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        if (bearer != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (publicKey != null) request.Headers.Add("apikey", publicKey);
        if (write?.ProfileId is Guid id) request.Headers.Add("X-Nuvio-Profile-Id", id.ToString("D"));
        if (write?.IfMatch is { } revision) request.Headers.IfMatch.Add(revision);
        try
        {
            // Full library and history snapshots can exceed the normal client response cap.
            var largeSync = typeof(T) == typeof(LibrarySnapshot) || typeof(T) == typeof(LibraryDeltaPage) ||
                LargeHistoryResponse<T>();
            using var deadline = largeSync ? CancellationTokenSource.CreateLinkedTokenSource(ct) : null;
            deadline?.CancelAfter(client.Timeout);
            var completion = largeSync ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead;
            using var response = await client.SendAsync(request, completion, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (response.StatusCode == HttpStatusCode.Unauthorized && bearer != null) throw new TokenExpiredException();
            if (write?.IfMatch != null && response.StatusCode == HttpStatusCode.PreconditionFailed)
                throw new SettingsChangedBeforeWriteException();
            if (write?.ProfileId != null && response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict)
                throw new AccountException("The profile changed on the server. Select a profile again.") { ProfileRetired = true };
            if (response.StatusCode == HttpStatusCode.Forbidden &&
                (typeof(T) == typeof(Domain.Party.PartySnapshot) && address.EndsWith("/heartbeat", StringComparison.Ordinal)
                    || Connection.IsChatResponse<T>()))
                throw new Application.Party.PartyException("You are no longer in the room.", true);
            if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge && typeof(T) == typeof(PushResponse))
                throw new LibraryBatchTooLargeException();
            if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge && typeof(T) == typeof(HistoryPushResponse))
                throw new HistoryBatchTooLargeException();
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden &&
                address.EndsWith("/auth/refresh", StringComparison.Ordinal))
                throw new RefreshRejectedException();
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden &&
                address.EndsWith("/auth/v1/token?grant_type=refresh_token", StringComparison.Ordinal))
                throw new RefreshRejectedException();
            if (!response.IsSuccessStatusCode)
                throw new AccountException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized when address.EndsWith("/auth/login", StringComparison.Ordinal) =>
                        "Incorrect email or password.",
                    HttpStatusCode.Unauthorized => "Your session expired. Sign in again.",
                    HttpStatusCode.Forbidden => "This action is disabled on the server.",
                    HttpStatusCode.Conflict when address.EndsWith("/auth/signup", StringComparison.Ordinal) =>
                        "An account already uses this email.",
                    HttpStatusCode.BadRequest => "The server rejected the request. Check the details you entered.",
                    HttpStatusCode.TooManyRequests => "Too many requests. Try again later.",
                    _ => $"Nuvio server request failed (HTTP {(int)response.StatusCode})."
                });
            if (typeof(T) == typeof(bool) && (response.StatusCode == HttpStatusCode.NoContent || publicKey != null))
                return (T)(object)true;
            if (deadline != null)
            {
                const int maxSyncBytes = 64 * 1024 * 1024;
                if (response.Content.Headers.ContentLength > maxSyncBytes) throw InvalidResponse();
                await response.Content.LoadIntoBufferAsync(maxSyncBytes, deadline.Token).ConfigureAwait(false);
                var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                return await JsonSerializer.DeserializeAsync<T>(stream, Json, deadline.Token).ConfigureAwait(false)
                    ?? throw InvalidResponse();
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (typeof(T) == typeof(Discovery) && bytes.Length > 65536) throw InvalidResponse();
            var result = JsonSerializer.Deserialize<T>(bytes, Json) ?? throw InvalidResponse();
            if (result is SettingsEnvelope settings) settings.ReadRevision(response.Headers.ETag);
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AccountException("The Nuvio server timed out.");
        }
        catch (HttpRequestException) { throw new AccountException("Could not reach the Nuvio server."); }
        catch (JsonException) { throw InvalidResponse(); }
    }

    private sealed class Endpoint(NativeAccountGateway gateway, string server, Capabilities capabilities) : IAccountEndpoint
    {
        public bool PasswordEnabled => capabilities.EmailPasswordAuth;
        public bool SignupEnabled => capabilities.SignupEnabled;
        public bool LinkEnabled => capabilities.TvLogin;
        public bool PartiesEnabled => capabilities.WatchParty;
        public bool VoiceEnabled => capabilities.VoiceChat;
        public string Server => server;
        public ISessionLease AcquireLease() => gateway.AcquireLease();
        public bool DueForRenewal(Tokens tokens) => gateway.DueForRenewal(tokens);

        public Task<T> SendAsync<T>(string path, object? body, CancellationToken ct, string? token = null,
            HttpMethod? method = null, SyncWrite? write = null) =>
            gateway.RequestAsync<T>($"{server}/v1/{path}", body, token, ct, method, write: write);

        public async Task<Tokens> AuthenticateAsync(string path, object body, CancellationToken ct)
        {
            var tokens = await SendAsync<Tokens>($"auth/{path}", body, ct).ConfigureAwait(false);
            return gateway.ValidateTokens(tokens);
        }

        public async Task<IAccountConnection> LoginAsync(string email, string password, bool signUp, CancellationToken ct)
        {
            var tokens = await AuthenticateAsync(signUp ? "signup" : "login",
                new { email, password, Device }, ct).ConfigureAwait(false);
            return new Connection(this, tokens);
        }

        public async Task<IDeviceLink> StartLinkAsync(CancellationToken ct)
        {
            var challenge = await SendAsync<Challenge>("auth/tv-login/start",
                new { DeviceName = "Windows" }, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(challenge.Code) || string.IsNullOrWhiteSpace(challenge.DeviceNonce))
                throw InvalidResponse();
            return new DeviceLink(this, challenge);
        }
    }

    private sealed class DeviceLink(Endpoint endpoint, Challenge challenge) : IDeviceLink
    {
        public string Code => challenge.Code;
        private DateTimeOffset deadline = challenge.ExpiresAt;
        private int interval = challenge.PollIntervalSeconds;

        private static AccountException Expired() => new("The device code expired. Request a new code.");

        public async Task<bool> PollAsync(CancellationToken ct)
        {
            var delay = TimeSpan.FromSeconds(Math.Max(interval, 1));
            if (DateTimeOffset.UtcNow + delay >= deadline) throw Expired();
            await Task.Delay(delay, ct).ConfigureAwait(false);
            if (DateTimeOffset.UtcNow >= deadline) throw Expired();
            var path = $"auth/tv-login/poll?code={Uri.EscapeDataString(Code)}&device_nonce={Uri.EscapeDataString(challenge.DeviceNonce)}";
            var result = await endpoint.SendAsync<LinkStatus>(path, null, ct).ConfigureAwait(false);
            interval = result.PollIntervalSeconds;
            if (result.ExpiresAt < deadline) deadline = result.ExpiresAt;
            return result.Status switch
            {
                "pending" => false,
                "approved" => true,
                _ => throw Expired()
            };
        }

        public async Task<IAccountConnection> ExchangeAsync(CancellationToken ct)
        {
            if (DateTimeOffset.UtcNow >= deadline) throw Expired();
            var tokens = await endpoint.AuthenticateAsync("tv-login/exchange",
                new { Code, challenge.DeviceNonce, Device }, ct).ConfigureAwait(false);
            return new Connection(endpoint, tokens);
        }
    }

    private sealed partial class ProfileSync(Connection owner, AccountProfile profile) : IProfileSyncRemote
    {
        // Bind writes to the original unlock, even if another directory read later reuses its slot.
        private readonly Guid? profileId = Guid.TryParse(profile.Id, out var id) ? id : null;
        private readonly string prefix = FormattableString.Invariant($"sync/profiles/{profile.ProfileIndex}/");

        private Task<T> AuthorizedAsync<T>(string path, object? body, CancellationToken ct, HttpMethod? method = null,
            EntityTagHeaderValue? ifMatch = null)
        {
            if (path != "sync/overview" && !path.StartsWith(prefix, StringComparison.Ordinal))
                throw InvalidResponse();
            var write = method == null ? null : new SyncWrite(profileId, ifMatch);
            return owner.AuthorizedAsync<T>(path, body, ct, method, write);
        }
    }

    private sealed partial class Connection(Endpoint endpoint, Tokens initial, ISessionLease? saved = null)
        : IAccountConnection, IProfileBookmarkStore
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        private Tokens? tokens = initial;
        private ISessionLease? lease = saved;
        public bool IsRemembered => lease != null;
        public ProfileBookmark? Bookmark { get; set; }
        public string Server => endpoint.Server;
        public string UserId { get; } = initial.User.Id;
        public string Email { get; } = initial.User.Email;

        private static AccountException SignedOut() => new("Your session expired. Sign in again.");

        public IProfileSyncRemote OpenProfileSync(AccountProfile profile) => new ProfileSync(this, profile);

        public async Task<T> AuthorizedAsync<T>(string path, object? body, CancellationToken ct, HttpMethod? method = null,
            SyncWrite? write = null)
        {
            // Refresh tokens rotate once. A second concurrent refresh would invalidate this session.
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var current = tokens ?? throw SignedOut();
                if (!endpoint.DueForRenewal(current))
                {
                    try { return await endpoint.SendAsync<T>(path, body, ct, current.AccessToken, method, write).ConfigureAwait(false); }
                    catch (TokenExpiredException) { /* Server invalidated the access token before its deadline. */ }
                }
                var rotated = await RefreshAsync(endpoint, UserId, current.RefreshToken, ct).ConfigureAwait(false);
                tokens = rotated;
                if (rotated == null)
                {
                    ReleaseLease(clear: true);
                    throw SignedOut();
                }
                if (lease != null)
                {
                    try { await SaveAsync(lease, Server, rotated, CancellationToken.None, Bookmark).ConfigureAwait(false); }
                    catch (AccountException)
                    {
                        ReleaseLease(clear: true);
                        throw;
                    }
                }
                try { return await endpoint.SendAsync<T>(path, body, ct, rotated.AccessToken, method, write).ConfigureAwait(false); }
                catch (TokenExpiredException) { throw SignedOut(); }
            }
            finally { gate.Release(); }
        }

        public async Task<IReadOnlyList<AccountProfile>> ProfilesAsync(CancellationToken ct) =>
            await AuthorizedAsync<AccountProfile[]>("profiles", null, ct).ConfigureAwait(false);

        public Task<PinVerification> VerifyPinAsync(int slot, string pin, CancellationToken ct) =>
            AuthorizedAsync<PinVerification>($"profiles/{slot}/pin/verify", new { pin }, ct);

        public async Task RememberAsync(CancellationToken ct)
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var current = tokens ?? throw SignedOut();
                if (lease != null) return;
                var target = endpoint.AcquireLease();
                try
                {
                    await SaveAsync(target, Server, current, ct).ConfigureAwait(false);
                    lease = target;
                }
                finally { if (lease == null) target.Dispose(); }
            }
            finally { gate.Release(); }
        }

        public async Task SaveBookmarkAsync(ProfileBookmark? bookmark, CancellationToken ct)
        {
            // Share the token rotation gate so a bookmark write cannot restore a consumed credential.
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (tokens == null || lease == null) throw SignedOut();
                await SaveAsync(lease, Server, tokens, ct, bookmark).ConfigureAwait(false);
                Bookmark = bookmark;
            }
            finally { gate.Release(); }
        }

        private void ReleaseLease(bool clear)
        {
            var target = lease;
            lease = null;
            if (target == null) return;
            try { if (clear) target.Clear(); }
            finally { target.Dispose(); }
        }

        public async Task DisconnectAsync(bool preserveRememberedSession, CancellationToken ct)
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var current = tokens;
                tokens = null;
                if (lease != null && preserveRememberedSession)
                {
                    ReleaseLease(clear: false);
                    return;
                }
                // Even if the caller has cancelled or the server is down, always attempt local deletion.
                try { ReleaseLease(clear: true); }
                finally
                {
                    if (current != null)
                        await endpoint.SendAsync<bool>("auth/logout", new { current.RefreshToken }, ct).ConfigureAwait(false);
                }
            }
            finally { gate.Release(); }
        }
    }
}
