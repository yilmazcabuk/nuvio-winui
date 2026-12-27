using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;

namespace Nuvio.Application.Accounts;

/// <summary>Only the selected profile may use this account's library until the selection changes.</summary>
public sealed class UnlockedProfile : ILibraryRemote
{
    private readonly ILibraryRemote remote;
    private readonly Func<bool> current;
    public AccountProfile Profile { get; }

    internal UnlockedProfile(AccountProfile profile, ILibraryRemote remote, Func<bool> current)
    {
        Profile = profile;
        this.remote = remote;
        this.current = current;
    }

    private void Check(int slot, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (slot != Profile.ProfileIndex || !current()) throw new AccountException("Unlock this profile again.");
    }

    private async Task<T> ReadAsync<T>(int slot, CancellationToken ct, Func<Task<T>> request)
    {
        Check(slot, ct);
        var result = await request().ConfigureAwait(false);
        Check(slot, ct);
        return result;
    }

    public Task<long> GetCursorAsync(int slot, CancellationToken ct) =>
        ReadAsync(slot, ct, () => remote.GetCursorAsync(slot, ct));

    public Task<LibrarySnapshot> SnapshotAsync(int slot, CancellationToken ct) =>
        ReadAsync(slot, ct, () => remote.SnapshotAsync(slot, ct));

    public Task<LibraryDeltaPage> DeltasAsync(int slot, long since, int limit, CancellationToken ct) =>
        ReadAsync(slot, ct, () => remote.DeltasAsync(slot, since, limit, ct));

    public async Task PushAsync(int slot, IReadOnlyList<LibraryTitle> items, CancellationToken ct)
    {
        Check(slot, ct);
        await remote.PushAsync(slot, items, ct).ConfigureAwait(false);
        Check(slot, ct);
    }

    public async Task DeleteAsync(int slot, string contentId, CancellationToken ct)
    {
        Check(slot, ct);
        await remote.DeleteAsync(slot, contentId, ct).ConfigureAwait(false);
        Check(slot, ct);
    }
}
