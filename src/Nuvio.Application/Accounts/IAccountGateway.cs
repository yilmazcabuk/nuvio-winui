using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;
using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Accounts;

public class AccountException(string message) : Exception(message)
{
    public bool ProfileRetired { get; init; }
    // Set only when the server explicitly declined the pre-write PIN challenge.
    public bool PinRejected { get; init; }
}

/// <summary>An in-memory identity. Authentication credentials stay inside the adapter.</summary>
public interface IAccountSession
{
    string UserId { get; }
    string Email { get; }
    string Server { get; }
    bool IsRemembered { get; }
    bool IsLegacy => false;
}

/// <summary>Supabase profiles expose a read-only snapshot, independent of native sync cursors.</summary>
public interface ILegacyAccountConnection : IAccountConnection
{
    Task<IReadOnlyList<LibraryTitle>> ReadTitlesAsync(int slot, CancellationToken ct);
}

public interface IAccountGateway
{
    Task<IAccountEndpoint> DiscoverAsync(string server, CancellationToken ct);
    Task<IAccountConnection?> RestoreAsync(CancellationToken ct);
    Task ForgetAsync(CancellationToken ct);
}

public interface IAccountEndpoint
{
    string Server { get; }
    bool IsLegacy => false;
    bool PasswordEnabled { get; }
    bool SignupEnabled { get; }
    bool LinkEnabled { get; }
    Task<IAccountConnection> LoginAsync(string email, string password, bool signUp, CancellationToken ct);
    Task<IDeviceLink> StartLinkAsync(CancellationToken ct);
}

public interface IDeviceLink
{
    string Code { get; }
    /// <summary>Wait until the next allowed poll. An expired link fails the operation.</summary>
    Task<bool> PollAsync(CancellationToken ct);
    Task<IAccountConnection> ExchangeAsync(CancellationToken ct);
}

public readonly record struct PinVerification(bool Unlocked, long RetryAfterSeconds);

/// <summary>All synced resources share the same profile identity for the lifetime of an unlock.</summary>
public interface IProfileSyncRemote : ILibraryRemote, IHistoryRemote, IProfileSettingsRemote;

public interface IAccountConnection : IAccountSession
{
    Task<IReadOnlyList<AccountProfile>> ProfilesAsync(CancellationToken ct);
    Task<PinVerification> VerifyPinAsync(int slot, string pin, CancellationToken ct);
    IProfileSyncRemote? OpenProfileSync(AccountProfile profile);
    Task RememberAsync(CancellationToken ct);
    Task DisconnectAsync(bool preserveRememberedSession, CancellationToken ct);
}
