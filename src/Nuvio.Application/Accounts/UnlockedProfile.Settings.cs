using Nuvio.Application.Settings;

namespace Nuvio.Application.Accounts;

public sealed partial class UnlockedProfile : IProfileSettingsRemote
{
    private IProfileSettingsRemote SettingsRemote => connection as IProfileSettingsRemote
        ?? throw new AccountException("This server does not support profile settings.");

    public async Task<RemoteProfileSettings> ReadSettingsAsync(int slot, CancellationToken ct)
    {
        var snapshot = await ReadAsync(slot, ct, () => SettingsRemote.ReadSettingsAsync(slot, ct)).ConfigureAwait(false);
        await VerifyOwnerAsync(slot, ct).ConfigureAwait(false);
        return snapshot;
    }

    public async Task PushSettingsAsync(int slot, RemoteProfileSettings basis, ProfileSettingsUpdate update, CancellationToken ct)
    {
        await VerifyOwnerAsync(slot, ct).ConfigureAwait(false);
        await SettingsRemote.PushSettingsAsync(slot, basis, update, ct).ConfigureAwait(false);
        Check(slot, ct);
    }
}
