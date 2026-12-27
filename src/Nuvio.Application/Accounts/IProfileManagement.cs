using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Accounts;

public interface IProfileManagement
{
    Task<IReadOnlyList<ProfileAvatar>> AvatarsAsync(CancellationToken ct);
    Task<IReadOnlyList<ProfileBackground>> BackgroundsAsync(CancellationToken ct);
    Task UpsertAsync(int slot, ProfileIdentity identity, bool primaryAddons, bool primaryPlugins, CancellationToken ct);
    Task ChangePinAsync(int slot, string? currentPin, string? newPin, CancellationToken ct);
    Task DeleteAsync(int slot, CancellationToken ct);
}
