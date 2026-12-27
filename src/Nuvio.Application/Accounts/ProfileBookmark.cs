using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Accounts;

/// <summary>Startup hint within an already remembered account. It grants no access.</summary>
public sealed record ProfileBookmark(string Id, int Slot);

public interface IProfileBookmarkStore
{
    ProfileBookmark? Bookmark { get; }
    Task SaveBookmarkAsync(ProfileBookmark? bookmark, CancellationToken ct);
}

public sealed partial class AccountService
{
    public static bool RemembersProfile(IAccountSession session) =>
        Active(session).Connection is IProfileBookmarkStore { Bookmark: not null };

    /// <summary>Offer the original selection once. Switching profiles must always redisplay the picker.</summary>
    public static AccountProfile? TakeStartupProfile(IAccountSession session) =>
        Active(session).TakeStartupProfile();
}
