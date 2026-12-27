using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Accounts;

public sealed class AccountService(IAccountGateway gateway)
{
    private sealed class Session(IAccountConnection connection) : IAccountSession
    {
        public string UserId => connection.UserId;
        public string Email => connection.Email;
        public string Server => connection.Server;
        public IAccountConnection Connection => connection;
        public IReadOnlyList<AccountProfile> Profiles { get; set; } = [];
        public bool Closed { get; set; }
    }

    public async Task<IAccountSession> LoginAsync(
        string server, string email, string password, bool signUp, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
            throw new AccountException("Enter your email and password.");
        if (signUp && password.EnumerateRunes().Count() is < 8 or > 128)
            throw new AccountException("Use a password between 8 and 128 characters.");

        var endpoint = await gateway.DiscoverAsync(server, ct).ConfigureAwait(false);
        if (!endpoint.PasswordEnabled) throw new AccountException("Password sign-in is unavailable on this server.");
        if (signUp && !endpoint.SignupEnabled) throw new AccountException("Sign-up is disabled on this server.");
        var account = await endpoint.LoginAsync(email.Trim(), password, signUp, ct).ConfigureAwait(false);
        return new Session(account);
    }

    public async Task<IAccountSession> LinkAsync(
        string server, IProgress<string> code, CancellationToken ct = default)
    {
        var endpoint = await gateway.DiscoverAsync(server, ct).ConfigureAwait(false);
        if (!endpoint.LinkEnabled) throw new AccountException("Device linking is disabled on this server.");
        var link = await endpoint.StartLinkAsync(ct).ConfigureAwait(false);
        code.Report(link.Code);
        while (!await link.PollAsync(ct).ConfigureAwait(false)) ct.ThrowIfCancellationRequested();
        ct.ThrowIfCancellationRequested();
        return new Session(await link.ExchangeAsync(ct).ConfigureAwait(false));
    }

    private static Session Active(IAccountSession account) =>
        account is Session { Closed: false } session ? session : throw new AccountException("Sign in again.");

    public async Task<IReadOnlyList<AccountProfile>> ProfilesAsync(
        IAccountSession session, CancellationToken ct = default)
    {
        var active = Active(session);
        var profiles = await active.Connection.ProfilesAsync(ct).ConfigureAwait(false);
        if (profiles.Any(p => p is null || !p.HasValidSlot || string.IsNullOrWhiteSpace(p.Id)) ||
            profiles.DistinctBy(p => p.ProfileIndex).Count() != profiles.Count)
            throw new AccountException("The server returned invalid profiles.");
        ct.ThrowIfCancellationRequested();
        return Active(session).Profiles = Array.AsReadOnly(profiles.ToArray());
    }

    public async Task<IReadOnlyList<LibraryTitle>> LibraryAsync(
        IAccountSession session, AccountProfile profile, string? pin, CancellationToken ct = default)
    {
        var active = Active(session);
        // A different account or an updated profile can reuse a slot with a different PIN policy.
        if (!active.Profiles.Any(p => ReferenceEquals(p, profile)))
            throw new AccountException("Select a profile from this account.");
        if (profile.PinEnabled)
        {
            if (!AccountProfile.IsPin(pin)) throw new AccountException("Enter the four-digit profile PIN.");
            var result = await active.Connection.VerifyPinAsync(profile.ProfileIndex, pin!, ct).ConfigureAwait(false);
            if (!result.Unlocked)
                throw new AccountException(result.RetryAfterSeconds > 0
                    ? $"Try again in {result.RetryAfterSeconds} seconds." : "Incorrect profile PIN.");
        }
        ct.ThrowIfCancellationRequested();
        var titles = await Active(session).Connection.LibraryAsync(profile.ProfileIndex, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        Active(session);
        return titles;
    }

    public Task LogoutAsync(IAccountSession session, CancellationToken ct = default)
    {
        var active = Active(session);
        active.Closed = true;
        active.Profiles = [];
        return active.Connection.LogoutAsync(ct);
    }
}
