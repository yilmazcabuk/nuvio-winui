using Nuvio.Application.Settings;

namespace Nuvio.Application.Accounts;

public sealed partial class UnlockedProfile : IProfileSettingsRemote
{
    public async Task<RemoteProfileSettings> ReadSettingsAsync(int slot, CancellationToken ct)
    {
        var snapshot = await ReadAsync(slot, ct, () => Remote.ReadSettingsAsync(slot, ct)).ConfigureAwait(false);
        await VerifyOwnerAsync(slot, ct).ConfigureAwait(false);
        return snapshot;
    }

    public Task PushSettingsAsync(int slot, RemoteProfileSettings basis, ProfileSettingsUpdate update, CancellationToken ct) =>
        WriteAsync(slot, ct, () => Remote.PushSettingsAsync(slot, basis, update, ct));
}
