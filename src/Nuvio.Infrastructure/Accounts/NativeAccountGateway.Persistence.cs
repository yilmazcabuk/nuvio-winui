using System.Security.Cryptography;
using System.Text.Json;
using Nuvio.Application.Accounts;

namespace Nuvio.Infrastructure.Accounts;

public sealed partial class NativeAccountGateway
{
    private sealed class SavedSession(string server, string userId, string refreshToken)
    {
        public string Server { get; } = server;
        public string UserId { get; } = userId;
        public string RefreshToken { get; } = refreshToken;
    }

    private ISessionLease AcquireLease() =>
        store?.Acquire() ?? throw new AccountException("Remembering sign-ins is unavailable.");

    public Task ForgetAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var lease = store?.Acquire();
        lease?.Clear();
        return Task.CompletedTask;
    }

    public async Task<IAccountConnection?> RestoreAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (store == null) return null;
        ISessionLease? lease = store.Acquire();
        try
        {
            var saved = await ReadAsync(lease, ct).ConfigureAwait(false);
            if (saved == null) return null;
            var endpoint = await DiscoverEndpointAsync(saved.Server, ct).ConfigureAwait(false);
            if (endpoint.Server != saved.Server) throw UnreadableSession();

            var rotated = await RefreshAsync(endpoint, saved.UserId, saved.RefreshToken, true, ct).ConfigureAwait(false);
            if (rotated == null)
            {
                lease.Clear();
                return null;
            }
            try { await SaveAsync(lease, saved.Server, rotated, CancellationToken.None).ConfigureAwait(false); }
            catch (AccountException)
            {
                lease.Clear();
                throw;
            }
            ct.ThrowIfCancellationRequested();
            var connection = new Connection(endpoint, rotated, lease);
            lease = null; // Ownership transfers to the active connection until logout or close.
            return connection;
        }
        finally { lease?.Dispose(); }
    }

    private static AccountException UnreadableSession() => new("The saved sign-in is invalid. Sign in again.");

    private static async Task<SavedSession?> ReadAsync(ISessionLease lease, CancellationToken ct)
    {
        var bytes = await lease.ReadAsync(ct).ConfigureAwait(false);
        if (bytes == null) return null;
        try
        {
            var saved = JsonSerializer.Deserialize<SavedSession>(bytes, Json);
            if (saved == null || string.IsNullOrWhiteSpace(saved.UserId) || string.IsNullOrWhiteSpace(saved.RefreshToken) ||
                saved.Server != BaseAddress(saved.Server, input: true))
                throw UnreadableSession();
            return saved;
        }
        catch (JsonException) { throw UnreadableSession(); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static async Task SaveAsync(ISessionLease lease, string server, Tokens tokens, CancellationToken ct)
    {
        var data = new SavedSession(server, tokens.User.Id, tokens.RefreshToken);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, Json);
        try { await lease.SaveAsync(bytes, ct).ConfigureAwait(false); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static async Task<Tokens?> RefreshAsync(
        Endpoint endpoint, string userId, string refreshToken, bool remembered, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            // The server consumes a refresh token once. Once started, let the bounded request
            // finish and replace the local credential before observing cancellation again.
            var rotated = await endpoint.AuthenticateAsync("refresh", new { refreshToken },
                remembered ? CancellationToken.None : ct).ConfigureAwait(false);
            return rotated.User.Id == userId ? rotated : null;
        }
        catch (RefreshRejectedException) { return null; }
    }
}
