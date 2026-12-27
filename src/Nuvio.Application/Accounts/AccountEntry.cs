using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Accounts;

public sealed record OpenAccount(IAccountSession Session, IReadOnlyList<AccountProfile> Profiles);

/// <summary>Only hand a usable session to the profile picker after profile lookup succeeds.</summary>
public sealed class AccountEntry(AccountService accounts)
{
    public async Task<OpenAccount?> RestoreAsync(CancellationToken ct)
    {
        var session = await accounts.RestoreAsync(ct).ConfigureAwait(false);
        return session == null ? null : await PrepareAsync(session, null, ct).ConfigureAwait(false);
    }

    public async Task<OpenAccount> SignInAsync(Func<CancellationToken, Task<IAccountSession>> authenticate,
        bool remember, CancellationToken ct)
    {
        var session = await authenticate(ct).ConfigureAwait(false);
        return await PrepareAsync(session, remember, ct).ConfigureAwait(false);
    }

    private async Task<OpenAccount> PrepareAsync(IAccountSession session, bool? remember, CancellationToken ct)
    {
        try
        {
            var profiles = await accounts.ProfilesAsync(session, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (remember == true) await accounts.RememberAsync(session, ct).ConfigureAwait(false);
            else if (remember == false) await accounts.ForgetAsync(ct).ConfigureAwait(false);
            return new(session, profiles);
        }
        catch
        {
            // A profile lookup can fail transiently after a successful token rotation.
            await CloseAsync(session).ConfigureAwait(false);
            throw;
        }
    }

    public async Task CloseAsync(IAccountSession session)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await accounts.CloseAsync(session, timeout.Token).ConfigureAwait(false); }
        catch (Exception e) when (e is AccountException or OperationCanceledException) { }
    }
}
