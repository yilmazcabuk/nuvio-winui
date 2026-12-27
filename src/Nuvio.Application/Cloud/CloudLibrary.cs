using Nuvio.Application.Playback;
using Nuvio.Domain.Cloud;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Cloud;

/// <summary>Bound to one unlocked profile. A new credential invalidates prior files and cache lookups.</summary>
public sealed partial class CloudLibrary(int slot, ICloudStore store, ICloudRemote remote, TimeProvider clock) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private CloudData? data;
    private CloudAccount Current => data!.Find(data.Current) ?? throw new CloudException("Connect a provider first.");

    private CloudListing Listing()
    {
        var account = data!.Find(data.Current);
        var connected = data.Accounts.Select(item => item.Provider).ToArray();
        return new(data.Current, account != null, data.LibraryEnabled ? account?.Files ?? [] : [],
            data.LibraryEnabled ? account?.Selected : null, connected,
            connected.Length > 0 && data.LibraryEnabled, connected.Length > 0 && data.ResolvingEnabled);
    }

    public Task<CloudListing> OpenAsync(CancellationToken ct = default) =>
        UseAsync(_ => Task.FromResult(Listing()), ct);

    public Task<CloudListing> SelectAsync(CloudProvider provider, CancellationToken ct = default) =>
        UseAsync(token => CommitAsync(data! with { Current = provider }, token), ct);

    public Task<CloudListing> ConfigureAsync(bool libraryEnabled, bool resolvingEnabled, CancellationToken ct = default) =>
        UseAsync(token => data!.Accounts.Length == 0 ? throw new CloudException("Connect a provider first.") :
            CommitAsync(data with { LibraryEnabled = libraryEnabled, ResolvingEnabled = resolvingEnabled }, token), ct);

    public Task<CloudListing> ConnectAsync(CloudProvider provider, string key, CancellationToken ct = default) =>
        UseAsync(token => AcceptAsync(provider, key.Trim(), token), ct);

    public Task<CloudListing> AuthorizeAsync(CloudProvider provider, string clientId, IProgress<DeviceCode> display,
        CancellationToken ct = default) => UseAsync(async token =>
    {
        var key = await remote.AuthorizeAsync(provider, clientId.Trim(), display, token).ConfigureAwait(false);
        return await AcceptAsync(provider, key, token).ConfigureAwait(false);
    }, ct);

    private async Task<CloudListing> AcceptAsync(CloudProvider provider, string key, CancellationToken ct)
    {
        if (key.Length is 0 or > 4096 || key.Any(c => c < '!' || c > '~'))
            throw new CloudException("Enter a valid access token.");
        var existing = data!.Find(provider);
        var account = existing != null && existing.Token == key ? existing : new CloudAccount(provider, Guid.NewGuid(), key, []);
        await remote.ValidateAsync(account, ct).ConfigureAwait(false);
        return await CommitAsync(data.Set(account), ct).ConfigureAwait(false);
    }

    public Task<CloudListing> DisconnectAsync(CancellationToken ct = default) =>
        UseAsync(token => CommitAsync(data!.Remove(Current.Provider), token), ct);

    public Task<CloudListing> DisconnectAsync(CloudProvider provider, CancellationToken ct = default) =>
        UseAsync(token => CommitAsync(data!.Remove(provider), token), ct);

    public Task<CloudListing> RefreshAsync(CancellationToken ct = default) => UseAsync(async token =>
    {
        var account = Current;
        if (!data!.LibraryEnabled) throw new CloudException("Enable the cloud library to refresh files.");
        var files = await remote.ListAsync(account, token).ConfigureAwait(false);
        var selected = files.Any(file => file.StableKey == account.Selected) ? account.Selected : null;
        return await CommitAsync(data!.Set(account with { Files = files, Selected = selected }), token).ConfigureAwait(false);
    }, ct);

    public Task<PlaybackRequest> PlaybackAsync(CloudFile selected, CancellationToken ct = default) =>
        UseAsync(async token =>
        {
            var account = Current;
            var fromCloud = data!.LibraryEnabled && account.Files.Any(file => ReferenceEquals(file, selected));
            if (!fromCloud && !(cachedConnection == account.Connection && cachedFiles.Any(file => ReferenceEquals(file, selected))))
                throw new CloudException("The selected file changed. Refresh this provider.");
            // Signed media links often expire. Resolve again at every play, download and retry.
            var url = await remote.ResolveAsync(account, selected, token).ConfigureAwait(false);
            if (fromCloud && selected.StableKey != account.Selected)
                await CommitAsync(data!.Set(account with { Selected = selected.StableKey }), token).ConfigureAwait(false);
            var key = $"cloud:{account.Connection:N}:{selected.StableKey}";
            return new PlaybackRequest(new PlaybackSession(slot, key, key, selected.Name), url);
        }, ct);

    private async Task<CloudListing> CommitAsync(CloudData next, CancellationToken ct)
    {
        await store.SaveAsync(next, ct).ConfigureAwait(false);
        if (data!.Find(data.Current)?.Connection != next.Find(next.Current)?.Connection || !next.ResolvingEnabled)
        {
            availability.Clear();
            cachedFiles = [];
        }
        data = next;
        return Listing();
    }

    private async Task<T> UseAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct)
    {
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
        var token = operation.Token;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            data ??= await store.ReadAsync(token).ConfigureAwait(false);
            var result = await action(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is not (CloudException or OutOfMemoryException))
        {
            throw new CloudException("Could not reach this provider or save this profile. Try again.");
        }
        finally { gate.Release(); }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        remote.Dispose();
    }
}
