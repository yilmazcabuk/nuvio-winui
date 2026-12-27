using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Accounts;

public sealed class AccountException(string message) : Exception(message);

/// <summary>An in-memory identity. Authentication credentials stay inside the adapter.</summary>
public interface IAccountSession
{
    string UserId { get; }
    string Email { get; }
    string Server { get; }
    bool IsRemembered { get; }
}

public interface IAccountGateway
{
    Task<IAccountEndpoint> DiscoverAsync(string server, CancellationToken ct);
    Task<IAccountConnection?> RestoreAsync(CancellationToken ct);
    Task ForgetAsync(CancellationToken ct);
}

public interface IAccountEndpoint
{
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

public interface IAccountConnection : IAccountSession
{
    Task<IReadOnlyList<AccountProfile>> ProfilesAsync(CancellationToken ct);
    Task<PinVerification> VerifyPinAsync(int slot, string pin, CancellationToken ct);
    Task<IReadOnlyList<LibraryTitle>> LibraryAsync(int slot, CancellationToken ct);
    Task RememberAsync(CancellationToken ct);
    Task DisconnectAsync(bool preserveRememberedSession, CancellationToken ct);
}
