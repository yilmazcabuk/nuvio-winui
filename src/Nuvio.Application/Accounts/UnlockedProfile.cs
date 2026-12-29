using Nuvio.Application.Library;
using Nuvio.Domain.Accounts;
using Nuvio.Domain.Library;

namespace Nuvio.Application.Accounts;

/// <summary>Only the selected profile may use this account's sync services until the selection changes.</summary>
public sealed partial class UnlockedProfile : ILibraryRemote
{
    private readonly IAccountConnection connection;
    private readonly IProfileSyncRemote? sync;
    private IProfileSyncRemote Remote => sync ?? throw new AccountException("This server supports read-only access.");
    private readonly Func<bool> current;
    private volatile bool retired;
    public AccountProfile Profile { get; }
    private IReadOnlyList<LibraryTitle> legacyTitles = [];
    public IReadOnlyList<LibraryTitle> LegacyTitles
    {
        get
        {
            Check(Profile.ProfileIndex, CancellationToken.None);
            return legacyTitles;
        }
    }

    internal async Task LoadLegacyTitlesAsync(ILegacyAccountConnection legacy, CancellationToken ct)
    {
        int slot = Profile.ProfileIndex;
        var titles = await ReadAsync(slot, ct, () => legacy.ReadTitlesAsync(slot, ct)).ConfigureAwait(false);
        await VerifyOwnerAsync(slot, ct).ConfigureAwait(false);
        legacyTitles = Array.AsReadOnly(titles.ToArray());
    }

    internal UnlockedProfile(AccountProfile profile, IAccountConnection connection, Func<bool> current)
    {
        Profile = profile;
        this.connection = connection;
        sync = connection.OpenProfileSync(profile);
        this.current = current;
    }

    private void Check(int slot, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (retired) throw Retired();
        if (slot != Profile.ProfileIndex || !current()) throw new AccountException("Unlock this profile again.");
    }

    private static AccountException Retired() =>
        new("The profile changed on the server. Select a profile again.") { ProfileRetired = true };

    private async Task<T> ReadAsync<T>(int slot, CancellationToken ct, Func<Task<T>> request)
    {
        Check(slot, ct);
        var result = await request().ConfigureAwait(false);
        Check(slot, ct);
        return result;
    }

    public Task<long> GetCursorAsync(int slot, CancellationToken ct) =>
        ReadAsync(slot, ct, () => Remote.GetCursorAsync(slot, ct));

    public async Task<LibrarySnapshot> SnapshotAsync(int slot, CancellationToken ct)
    {
        var snapshot = await ReadAsync(slot, ct, () => Remote.SnapshotAsync(slot, ct)).ConfigureAwait(false);
        await VerifyOwnerAsync(slot, ct).ConfigureAwait(false);
        return snapshot;
    }

    public async Task<LibraryDeltaPage> DeltasAsync(int slot, long since, int limit, CancellationToken ct)
    {
        var page = await ReadAsync(slot, ct, () => Remote.DeltasAsync(slot, since, limit, ct)).ConfigureAwait(false);
        // Empty polls never replace cached data. Validate every page that could change it.
        if (page.Events.Count > 0) await VerifyOwnerAsync(slot, ct).ConfigureAwait(false);
        return page;
    }

    internal async Task VerifyOwnerAsync(int slot, CancellationToken ct)
    {
        // A different device may have deleted the profile and assigned its slot to a new one.
        var profiles = await ReadAsync(slot, ct, () => connection.ProfilesAsync(ct)).ConfigureAwait(false);
        AccountService.ValidateDirectory(profiles);
        if (!profiles.Any(p => p.ProfileIndex == slot && p.Id == Profile.Id && p.PinEnabled == Profile.PinEnabled))
        {
            // A successful conflicting lookup permanently invalidates this unlock, even if the slot changes back.
            retired = true;
            throw Retired();
        }
        Check(slot, ct);
    }

    private async Task WriteAsync(int slot, CancellationToken ct, Func<Task> write)
    {
        await VerifyOwnerAsync(slot, ct).ConfigureAwait(false);
        try { await write().ConfigureAwait(false); }
        catch (AccountException error) when (error.ProfileRetired)
        {
            // The server can detect a reassigned slot after our directory check.
            retired = true;
            throw;
        }
        Check(slot, ct);
    }

    public Task PushAsync(int slot, IReadOnlyList<LibraryTitle> items, CancellationToken ct) =>
        WriteAsync(slot, ct, () => Remote.PushAsync(slot, items, ct));

    public Task DeleteAsync(int slot, string contentId, CancellationToken ct) =>
        WriteAsync(slot, ct, () => Remote.DeleteAsync(slot, contentId, ct));
}
