using Nuvio.Application.Playback;
using Nuvio.Application.Profiles;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Servers;

namespace Nuvio.Application.Servers;

/// <summary>Serializes profile changes with token rotation. A rejected request gets one renewal attempt.</summary>
public sealed class ServerService(IProfileSnapshot<ServerState> store, IServerProvider provider, int slot, TimeProvider clock)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private ServerState? current;

    private async Task<ServerState> ReadAsync(CancellationToken ct)
    {
        var state = current ?? await store.LoadAsync(ct).ConfigureAwait(false) ?? new([]);
        if (state.Version != 1 || state.Connections.Any(c => c == null || c.Identity == null ||
            !Enum.IsDefined(c.Identity.Kind) || c.Identity.Id == Guid.Empty || string.IsNullOrWhiteSpace(c.Access)) ||
            state.Connections.DistinctBy(c => c.Identity.Id).Count() != state.Connections.Length)
            throw new InvalidDataException("The saved media server list is invalid.");
        return current = state;
    }

    private async Task SaveAsync(ServerConnection[] items, CancellationToken ct)
    {
        var state = new ServerState(items);
        await store.SaveAsync(state, ct).ConfigureAwait(false);
        current = state;
    }

    public async Task<ServerIdentity[]> ListAsync(CancellationToken ct = default)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try { return (await ReadAsync(ct).ConfigureAwait(false)).Connections.Select(c => c.Identity).ToArray(); }
        finally { gate.Release(); }
    }

    public async Task<ServerIdentity> ConnectAsync(ServerLogin login, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(login.Kind) || string.IsNullOrWhiteSpace(login.Secret) ||
            login.Kind != ServerKind.Plex && string.IsNullOrWhiteSpace(login.Username))
            throw new ServerException(ServerFailure.Rejected);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var previous = (await ReadAsync(ct).ConfigureAwait(false)).Connections;
            var connection = await provider.ConnectAsync(login, clock.GetUtcNow(), ct).ConfigureAwait(false);
            var old = previous.FirstOrDefault(c => c.Identity.Kind == connection.Identity.Kind &&
                c.Identity.Address == connection.Identity.Address && c.UserId == connection.UserId &&
                c.Identity.Account == connection.Identity.Account && c.ServerId == connection.ServerId);
            if (old != null)
                connection = connection with { Identity = connection.Identity with { Id = old.Identity.Id } };
            await SaveAsync([connection, .. previous.Where(c => c != old)], ct).ConfigureAwait(false);
            return connection.Identity;
        }
        finally { gate.Release(); }
    }

    public async Task ForgetAsync(Guid id, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var previous = (await ReadAsync(ct).ConfigureAwait(false)).Connections;
            await SaveAsync(previous.Where(c => c.Identity.Id != id).ToArray(), ct).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public Task<ServerPage> BrowseAsync(Guid id, ServerItem? parent = null, string? cursor = null, CancellationToken ct = default) =>
        WithSessionAsync(id, (connection, token) => provider.BrowseAsync(connection, parent, cursor, token), ct);

    public Task SetEpisodePlayedAsync(ServerSeriesWatch before, string episodeId, bool played,
        Action<ServerSeriesWatch> publish, CancellationToken ct = default) =>
        WithSessionAsync(before.ServerId, async (connection, token) =>
        {
            var edited = before.Edit(episodeId, played);
            if (ReferenceEquals(edited, before)) return false;
            publish(edited);
            try
            {
                await provider.SetPlayedAsync(connection, episodeId, played, token).ConfigureAwait(false);
                return true;
            }
            catch (Exception failure)
            {
                // Roll back first so an unavailable server cannot leave a false completion behind.
                publish(played ? before.Reconcile(before.Episodes) : before);
                if (failure is ServerException { Failure: ServerFailure.Offline or ServerFailure.Rejected } &&
                    !token.IsCancellationRequested)
                {
                    try
                    {
                        var page = await provider.BrowseAsync(connection, before.Series, before.Cursor, token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        publish(before.Reconcile(page));
                    }
                    catch (ServerException) { } // Keep the rollback and report only the original write failure.
                }
                throw;
            }
        }, ct);

    public async Task<ServerPlayback> PlayAsync(Guid id, ServerItem item, CancellationToken ct = default)
    {
        if (!item.Playable) throw new ServerException(ServerFailure.Unsupported);
        var stream = await WithSessionAsync(id, (connection, token) => provider.OpenAsync(connection, item, token), ct)
            .ConfigureAwait(false);
        // An opaque server key is local-only. Never sync a private server title as a public catalog match.
        string key = $"media-server:{id:N}:{item.Id}";
        var request = new PlaybackRequest(new PlaybackSession(slot, key, key, item.Name), stream.Source);
        return new ServerPlayback(request, clock, stream, (report, token) => WithSessionAsync(id, async (connection, t) =>
        {
            await stream.ReportAsync(connection, report, t).ConfigureAwait(false);
            return true;
        }, token));
    }

    private async Task<T> WithSessionAsync<T>(Guid id, Func<ServerConnection, CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var items = (await ReadAsync(ct).ConfigureAwait(false)).Connections;
            var connection = items.SingleOrDefault(c => c.Identity.Id == id) ?? throw new ServerException(ServerFailure.Expired);
            var now = clock.GetUtcNow();
            bool proactive = connection.Refresh != null && (connection.RenewAt ?? connection.Expires) <= now;
            if (!proactive)
            {
                try { return await operation(connection, ct).ConfigureAwait(false); }
                catch (ServerException e) when (e.Failure == ServerFailure.Expired && connection.Refresh != null) { }
            }
            if (connection.Refresh == null) throw new ServerException(ServerFailure.Expired);
            ServerConnection fresh;
            try { fresh = await provider.RefreshAsync(connection, now, ct).ConfigureAwait(false); }
            catch (ServerException e) when (proactive && connection.Expires > now && e.Failure == ServerFailure.Offline)
            {
                // A transient early renewal failure can still use the current token until it expires.
                return await operation(connection, ct).ConfigureAwait(false);
            }
            if (fresh.Identity != connection.Identity || fresh.UserId != connection.UserId || fresh.ServerId != connection.ServerId)
                throw new ServerException(ServerFailure.Expired);
            await SaveAsync(items.Select(item => item == connection ? fresh : item).ToArray(), ct).ConfigureAwait(false);
            return await operation(fresh, ct).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }
}
