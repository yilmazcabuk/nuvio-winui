using Nuvio.Application.Accounts;
using Nuvio.Desktop.Profiles;
using Nuvio.Domain.Accounts;

namespace Nuvio.Desktop.Home;

internal sealed partial class HomeViewModel
{
    public ProfileCard ProfileIcon { get; private set; } = new(profile, false, [], "");

    internal async Task ResolveProfileIconAsync(AccountService accounts, IAccountSession session, IReadOnlyList<ProfileAvatar> cached)
    {
        try
        {
            // A remembered profile can bypass the picker before it has requested the avatar catalog.
            var avatars = cached.Count > 0 ? cached : await accounts.AvatarsAsync(session, Lifetime);
            if (Lifetime.IsCancellationRequested) return;
            ProfileIcon = new(profile, false, avatars, session.Server);
            OnPropertyChanged(nameof(ProfileIcon));
        }
        catch (AccountException) { /* The profile initial remains visible offline. */ }
        catch (OperationCanceledException) when (Lifetime.IsCancellationRequested) { }
    }
}
