using System.Buffers.Text;
using System.Text.Json;
using Nuvio.Application.Accounts;
using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Domain.Accounts;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private static bool IsPublicKey(string? value)
    {
        if (value is not { Length: > 0 and <= 4096 }) return false;
        const string prefix = "sb_publishable_";
        if (value.StartsWith(prefix, StringComparison.Ordinal))
            return value.Length > prefix.Length && value.Skip(prefix.Length).All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

        // Older self-hosted servers advertise a JWT. Only the anonymous key belongs in a client.
        var parts = value.Split('.');
        if (parts.Length != 3 || value.Any(char.IsWhiteSpace) ||
            parts.Any(p => p.Length == 0 || !Base64Url.IsValid(p))) return false;
        try
        {
            using var payload = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]),
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            return payload.RootElement.ValueKind == JsonValueKind.Object &&
                payload.RootElement.TryGetProperty("role", out var role) &&
                role.ValueKind == JsonValueKind.String && role.ValueEquals("anon");
        }
        catch (JsonException) { return false; }
    }

    private static AccountException LegacyReadOnly() => new("This legacy server supports read-only access.");

    private sealed class LegacyEndpoint(NativeAccountGateway gateway, string server, string publicKey) : IAccountEndpoint
    {
        public string Server => server;
        public bool IsLegacy => true;
        public bool PasswordEnabled => true;
        public bool SignupEnabled => false;
        public bool LinkEnabled => false;
        public bool DueForRenewal(Tokens tokens) => gateway.DueForRenewal(tokens);

        public Task<T> PostAsync<T>(string path, object? body, string? token, CancellationToken ct) =>
            gateway.RequestAsync<T>($"{server}/{path}", body, token, ct, HttpMethod.Post, publicKey);

        public async Task<Tokens> TokenAsync(string grant, object body, CancellationToken ct)
        {
            var result = await PostAsync<Tokens>($"auth/v1/token?grant_type={grant}", body, null, ct).ConfigureAwait(false);
            return gateway.ValidateTokens(result);
        }

        public async Task<IAccountConnection> LoginAsync(string email, string password, bool signUp, CancellationToken ct)
        {
            if (signUp) throw LegacyReadOnly();
            var tokens = await TokenAsync("password", new { email, password }, ct).ConfigureAwait(false);
            return new LegacyConnection(this, tokens);
        }

        public Task<IDeviceLink> StartLinkAsync(CancellationToken ct) => throw LegacyReadOnly();
    }

    private sealed partial class LegacyConnection(LegacyEndpoint endpoint, Tokens initial) : ILegacyAccountConnection
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        private Tokens? tokens = initial;
        public string UserId { get; } = initial.User.Id;
        public string Email { get; } = initial.User.Email;
        public string Server => endpoint.Server;
        public bool IsRemembered => false;
        public bool IsLegacy => true;
        public ILibraryRemote Library => throw LegacyReadOnly();
        public IHistoryRemote History => throw LegacyReadOnly();
        public Task RememberAsync(CancellationToken ct) =>
            throw new AccountException("Turn off “Stay signed in on this PC” to use this legacy server.");

        private static AccountException Expired() => new("Your legacy session expired. Sign in again.");

        private async Task<T> RpcAsync<T>(string name, object args, CancellationToken ct)
        {
            string path = "rest/v1/rpc/" + name;
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var current = tokens ?? throw Expired();
                if (!endpoint.DueForRenewal(current))
                {
                    try { return await endpoint.PostAsync<T>(path, args, current.AccessToken, ct).ConfigureAwait(false); }
                    catch (TokenExpiredException) { /* Refresh once under the session lock. */ }
                }
                ct.ThrowIfCancellationRequested();
                // A transient failure can be retried. Only discard the session on a definite rejection.
                tokens = await RotateAsync(current, CancellationToken.None).ConfigureAwait(false);
                if (tokens == null) throw Expired();
                try { return await endpoint.PostAsync<T>(path, args, tokens.AccessToken, ct).ConfigureAwait(false); }
                catch (TokenExpiredException) { tokens = null; throw Expired(); }
            }
            finally { gate.Release(); }
        }

        private async Task<Tokens?> RotateAsync(Tokens current, CancellationToken ct)
        {
            try
            {
                var next = await endpoint.TokenAsync("refresh_token", new { current.RefreshToken }, ct).ConfigureAwait(false);
                return next.User.Id == UserId ? next : null;
            }
            catch (RefreshRejectedException) { return null; }
        }

        public async Task DisconnectAsync(bool preserveRememberedSession, CancellationToken ct)
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var current = tokens;
                tokens = null;
                if (current == null) return;
                const string logout = "auth/v1/logout?scope=local";
                try { await endpoint.PostAsync<bool>(logout, null, current.AccessToken, ct).ConfigureAwait(false); }
                catch (TokenExpiredException)
                {
                    // An expired access token does not end the refresh session on the server.
                    var rotated = await RotateAsync(current, ct).ConfigureAwait(false);
                    if (rotated == null) return;
                    try { await endpoint.PostAsync<bool>(logout, null, rotated.AccessToken, ct).ConfigureAwait(false); }
                    catch (TokenExpiredException) { throw new AccountException("Could not revoke the legacy session."); }
                }
            }
            finally { gate.Release(); }
        }
    }
}
