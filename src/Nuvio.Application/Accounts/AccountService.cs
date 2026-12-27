using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Accounts;

public sealed partial class AccountService(IAccountGateway gateway, TimeProvider? clock = null)
{
    private sealed class Session(IAccountConnection connection, TimeProvider? clock) : IAccountSession
    {
        public string UserId => connection.UserId;
        public string Email => connection.Email;
        public string Server => connection.Server;
        public bool IsRemembered => connection.IsRemembered;
        public bool IsLegacy => connection is ILegacyAccountConnection;
        public SessionMembership? Membership { get; } = connection is IMembershipRemote remote && clock != null
            ? new SessionMembership(remote, clock) : null;
        public IAccountConnection Connection => connection;
        public IReadOnlyList<AccountProfile> Profiles { get; set; } = [];
        public bool Closed { get; set; }
        public long Selection;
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
        return new Session(account, clock);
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
        return new Session(await link.ExchangeAsync(ct).ConfigureAwait(false), clock);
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
        var unlocked = await UnlockAsync(session, profile, pin, ct).ConfigureAwait(false);
        if (session.IsLegacy) return unlocked.LegacyTitles;
        return (await unlocked.SnapshotAsync(profile.ProfileIndex, ct).ConfigureAwait(false)).Items;
    }

    public async Task<UnlockedProfile> UnlockAsync(
        IAccountSession session, AccountProfile profile, string? pin, CancellationToken ct = default)
    {
        var active = Active(session);
        ct.ThrowIfCancellationRequested();
        long selection = Interlocked.Increment(ref active.Selection);
        bool Current() => selection == Volatile.Read(ref active.Selection) && !active.Closed &&
            active.Profiles.Any(p => ReferenceEquals(p, profile));
        // A different account or an updated profile can reuse a slot with a different PIN policy.
        if (!Current())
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
        if (!Current()) throw new AccountException("Select a profile again.");
        var unlocked = new UnlockedProfile(profile, active.Connection, Current);
        // The picker may have been open for a while. Check before showing even the local cache.
        await unlocked.VerifyOwnerAsync(profile.ProfileIndex, ct).ConfigureAwait(false);
        if (active.Connection is ILegacyAccountConnection legacy)
            await unlocked.LoadLegacyTitlesAsync(legacy, ct).ConfigureAwait(false);
        return unlocked;
    }

    /// <summary>Returns null for no saved sign-in or a rejected credential. Transient errors can be retried.</summary>
    public async Task<IAccountSession?> RestoreAsync(CancellationToken ct = default)
    {
        var connection = await gateway.RestoreAsync(ct).ConfigureAwait(false);
        return connection == null ? null : new Session(connection, clock);
    }

    public Task RememberAsync(IAccountSession session, CancellationToken ct = default) =>
        Active(session).Connection.RememberAsync(ct);

    /// <summary>Remove a previous saved sign-in after a successful, memory-only login.</summary>
    public Task ForgetAsync(CancellationToken ct = default) => gateway.ForgetAsync(ct);

    public Task LogoutAsync(IAccountSession session, CancellationToken ct = default) =>
        DisconnectAsync(session, preserveRememberedSession: false, ct);

    /// <summary>Close the window without revoking an explicitly remembered session.</summary>
    public Task CloseAsync(IAccountSession session, CancellationToken ct = default) =>
        DisconnectAsync(session, preserveRememberedSession: true, ct);

    private static Task DisconnectAsync(IAccountSession session, bool preserveRememberedSession, CancellationToken ct)
    {
        var active = Active(session);
        active.Closed = true;
        active.Membership?.Close();
        Interlocked.Increment(ref active.Selection);
        active.Profiles = [];
        return active.Connection.DisconnectAsync(preserveRememberedSession, ct);
    }
}
