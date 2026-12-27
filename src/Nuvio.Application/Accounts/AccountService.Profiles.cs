using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Accounts;

public sealed partial class AccountService
{
    private static IProfileManagement Management(Session active) =>
        active.Connection as IProfileManagement ?? throw new AccountException("Profile management is unavailable.");

    public Task<IReadOnlyList<ProfileAvatar>> AvatarsAsync(IAccountSession session, CancellationToken ct = default) =>
        Management(Active(session)).AvatarsAsync(ct);

    public Task<IReadOnlyList<ProfileBackground>> BackgroundsAsync(IAccountSession session, CancellationToken ct = default) =>
        Management(Active(session)).BackgroundsAsync(ct);

    public Task SaveProfileAsync(IAccountSession session, AccountProfile? profile, ProfileIdentity identity,
        string? currentPin, CancellationToken ct = default)
    {
        if (!identity.HasValidName) throw new AccountException("Enter a profile name of up to 64 characters.");
        if (!identity.HasValidColor) throw new AccountException("Choose a profile color.");
        var slot = profile?.ProfileIndex ?? AccountProfile.AvailableSlot(Active(session).Profiles)
            ?? throw new AccountException("This account already has six profiles.");
        return ChangeProfileAsync(session, profile, currentPin, management => management.UpsertAsync(slot,
            identity with { Name = identity.Name.Trim() }, profile?.UsesPrimaryAddons == true,
            profile?.UsesPrimaryPlugins == true, ct), ct);
    }

    public Task ChangeProfilePinAsync(IAccountSession session, AccountProfile profile, string? currentPin,
        string? newPin, CancellationToken ct = default)
    {
        if (newPin == null && !profile.PinEnabled) throw new AccountException("This profile has no PIN.");
        if (newPin != null && !AccountProfile.IsPin(newPin)) throw new AccountException("Enter a four-digit PIN.");
        return ChangeProfileAsync(session, profile, currentPin, management => management.ChangePinAsync(
            profile.ProfileIndex, profile.PinEnabled ? currentPin : null, newPin, ct), ct);
    }

    public Task DeleteProfileAsync(IAccountSession session, AccountProfile profile, string? currentPin,
        CancellationToken ct = default)
    {
        if (!profile.CanDelete()) throw new AccountException("The primary profile cannot be deleted.");
        return ChangeProfileAsync(session, profile, currentPin, management => management.DeleteAsync(profile.ProfileIndex, ct), ct);
    }

    private static async Task ChangeProfileAsync(IAccountSession session, AccountProfile? profile, string? currentPin,
        Func<IProfileManagement, Task> change, CancellationToken ct)
    {
        var active = Active(session);
        var snapshot = active.Profiles;
        if (profile != null && !snapshot.Any(p => ReferenceEquals(p, profile)))
            throw new AccountException("Select a profile from this account.");
        if (profile is { PinEnabled: true } && !AccountProfile.IsPin(currentPin))
            throw new AccountException("Enter the current four-digit PIN.");

        // The API writes by slot, so check the identity and policy again before reusing a slot.
        var current = await active.Connection.ProfilesAsync(ct).ConfigureAwait(false);
        if (!snapshot.SequenceEqual(current))
        {
            active.Profiles = [];
            throw new AccountException("Profiles changed on another device. Refresh the list and try again.");
        }
        if (profile is { PinEnabled: true })
        {
            var result = await active.Connection.VerifyPinAsync(profile.ProfileIndex, currentPin!, ct).ConfigureAwait(false);
            if (!result.Unlocked)
                throw new AccountException(result.RetryAfterSeconds > 0
                    ? $"Try again in {result.RetryAfterSeconds} seconds." : "Incorrect profile PIN.");
        }
        ct.ThrowIfCancellationRequested();
        if (!ReferenceEquals(Active(session).Profiles, snapshot))
            throw new AccountException("Profiles changed. Refresh the list and try again.");
        // A timeout may follow an accepted write. No previous profile can unlock a slot until reloaded.
        active.Profiles = [];
        await change(Management(active)).ConfigureAwait(false);
    }
}
