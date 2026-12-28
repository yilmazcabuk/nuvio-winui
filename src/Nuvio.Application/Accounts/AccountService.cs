using Nuvio.Domain.Accounts;

namespace Nuvio.Application.Accounts;

public sealed partial class AccountService(IAccountGateway gateway)
{
    private sealed class Session(IAccountConnection connection) : IAccountSession
    {
        public string UserId => connection.UserId;
        public string Email => connection.Email;
        public string Server => connection.Server;
        public bool IsRemembered => connection.IsRemembered;
        public bool IsLegacy => connection is ILegacyAccountConnection;
        public IAccountConnection Connection => connection;
        private readonly Lock gate = new();
        private long directoryVersion;
        private long selection;
        private volatile bool closed;
        private IReadOnlyList<AccountProfile> profiles = [];
        private ProfileBookmark? startup = (connection as IProfileBookmarkStore)?.Bookmark;
        public bool Closed => closed;
        public IReadOnlyList<AccountProfile> Profiles { get { lock (gate) return profiles; } }

        public AccountProfile? TakeStartupProfile()
        {
            lock (gate)
            {
                var saved = startup;
                startup = null;
                if (saved == null || closed || !IsRemembered) return null;
                return profiles.SingleOrDefault(p => p.Id == saved.Id && p.ProfileIndex == saved.Slot);
            }
        }

        public long BeginDirectoryRead()
        {
            lock (gate)
            {
                if (closed) throw StaleDirectory();
                return ++directoryVersion;
            }
        }

        public IReadOnlyList<AccountProfile> PublishDirectory(long version, IReadOnlyList<AccountProfile> updated)
        {
            lock (gate)
            {
                if (closed || version != directoryVersion) throw StaleDirectory();
                if (profiles.Count != 0) startup = null;
                selection++;
                return profiles = updated;
            }
        }

        public void InvalidateDirectory(IReadOnlyList<AccountProfile> expected)
        {
            lock (gate)
            {
                if (closed || !ReferenceEquals(expected, profiles)) throw StaleDirectory();
                ClearDirectory();
            }
        }

        public void Close()
        {
            lock (gate)
            {
                if (closed) throw new AccountException("Sign in again.");
                closed = true;
                ClearDirectory();
            }
        }

        private void ClearDirectory()
        {
            startup = null;
            directoryVersion++;
            selection++;
            profiles = [];
        }

        public Func<bool> BeginSelection(AccountProfile profile)
        {
            long attempt;
            lock (gate)
            {
                if (closed || !profiles.Any(p => ReferenceEquals(p, profile)))
                    throw new AccountException("Select a profile from this account.");
                startup = null;
                attempt = ++selection;
            }
            return () => { lock (gate) return !closed && attempt == selection; };
        }

        private static AccountException StaleDirectory() => new("Profiles changed. Refresh the list and try again.");
    }

    public enum CredentialError { None, Email, Password, RegistrationLength }

    public static CredentialError ValidateCredentials(string email, string password, bool signUp)
    {
        if (string.IsNullOrWhiteSpace(email)) return CredentialError.Email;
        if (string.IsNullOrEmpty(password)) return CredentialError.Password;
        if (signUp && password.EnumerateRunes().Count() is < 8 or > 128) return CredentialError.RegistrationLength;
        return CredentialError.None;
    }

    public async Task<IAccountSession> LoginAsync(
        string server, string email, string password, bool signUp, CancellationToken ct = default,
        SignInServer? selection = null)
    {
        var problem = ValidateCredentials(email, password, signUp);
        if (problem is CredentialError.Email or CredentialError.Password)
            throw new AccountException("Enter your email and password.");
        if (problem == CredentialError.RegistrationLength)
            throw new AccountException("Use a password between 8 and 128 characters.");

        var endpoint = await gateway.DiscoverAsync(server, ct).ConfigureAwait(false);
        selection?.Verify(endpoint);
        if (!endpoint.PasswordEnabled) throw new AccountException("Password sign-in is unavailable on this server.");
        if (signUp && !endpoint.SignupEnabled) throw new AccountException("Sign-up is disabled on this server.");
        var account = await endpoint.LoginAsync(email.Trim(), password, signUp, ct).ConfigureAwait(false);
        return new Session(account);
    }

    public async Task<IAccountSession> LinkAsync(
        string server, IProgress<string> code, CancellationToken ct = default, SignInServer? selection = null)
    {
        var endpoint = await gateway.DiscoverAsync(server, ct).ConfigureAwait(false);
        selection?.Verify(endpoint);
        if (!endpoint.LinkEnabled) throw new AccountException("Device linking is disabled on this server.");
        var link = await endpoint.StartLinkAsync(ct).ConfigureAwait(false);
        code.Report(link.Code);
        while (!await link.PollAsync(ct).ConfigureAwait(false)) ct.ThrowIfCancellationRequested();
        ct.ThrowIfCancellationRequested();
        return new Session(await link.ExchangeAsync(ct).ConfigureAwait(false));
    }

    private static Session Active(IAccountSession account) =>
        account is Session { Closed: false } session ? session : throw new AccountException("Sign in again.");

    internal static void ValidateDirectory(IReadOnlyList<AccountProfile> profiles)
    {
        if (profiles.Any(p => p is null || !p.HasValidSlot || string.IsNullOrWhiteSpace(p.Id)) ||
            profiles.DistinctBy(p => p.Id).Count() != profiles.Count ||
            profiles.DistinctBy(p => p.ProfileIndex).Count() != profiles.Count)
            throw new AccountException("The server returned invalid profiles.");
    }

    public async Task<IReadOnlyList<AccountProfile>> ProfilesAsync(
        IAccountSession session, CancellationToken ct = default)
    {
        var active = Active(session);
        ct.ThrowIfCancellationRequested();
        long version = active.BeginDirectoryRead();
        var profiles = await active.Connection.ProfilesAsync(ct).ConfigureAwait(false);
        ValidateDirectory(profiles);
        ct.ThrowIfCancellationRequested();
        return active.PublishDirectory(version, Array.AsReadOnly(profiles.ToArray()));
    }

    public async Task<IReadOnlyList<LibraryTitle>> LibraryAsync(
        IAccountSession session, AccountProfile profile, string? pin, CancellationToken ct = default)
    {
        var unlocked = await UnlockAsync(session, profile, pin, ct).ConfigureAwait(false);
        if (session.IsLegacy) return unlocked.LegacyTitles;
        return (await unlocked.SnapshotAsync(profile.ProfileIndex, ct).ConfigureAwait(false)).Items;
    }

    public async Task<UnlockedProfile> UnlockAsync(
        IAccountSession session, AccountProfile profile, string? pin, CancellationToken ct = default,
        bool? rememberProfile = null)
    {
        var active = Active(session);
        ct.ThrowIfCancellationRequested();
        // A different account or an updated profile can reuse a slot with a different PIN policy.
        var current = active.BeginSelection(profile);
        if (profile.PinEnabled)
        {
            if (!AccountProfile.IsPin(pin)) throw new AccountException("Enter the four-digit profile PIN.");
            var result = await active.Connection.VerifyPinAsync(profile.ProfileIndex, pin!, ct).ConfigureAwait(false);
            if (!result.Unlocked)
                throw new AccountException(result.RetryAfterSeconds > 0
                    ? $"Try again in {result.RetryAfterSeconds} seconds." : "Incorrect profile PIN.");
        }
        ct.ThrowIfCancellationRequested();
        if (!current()) throw new AccountException("Select a profile again.");
        var unlocked = new UnlockedProfile(profile, active.Connection, current);
        // The picker may have been open for a while. Check before showing even the local cache.
        await unlocked.VerifyOwnerAsync(profile.ProfileIndex, ct).ConfigureAwait(false);
        if (active.Connection is ILegacyAccountConnection legacy)
            await unlocked.LoadLegacyTitlesAsync(legacy, ct).ConfigureAwait(false);
        if (rememberProfile.HasValue && active.IsRemembered && active.Connection is IProfileBookmarkStore storage)
        {
            var bookmark = rememberProfile.Value ? new ProfileBookmark(profile.Id, profile.ProfileIndex) : null;
            if (bookmark != storage.Bookmark)
                await storage.SaveBookmarkAsync(bookmark, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (!current()) throw new AccountException("Select a profile again.");
        }
        return unlocked;
    }

    /// <summary>Returns null for no saved sign-in or a rejected credential. Transient errors can be retried.</summary>
    public async Task<IAccountSession?> RestoreAsync(CancellationToken ct = default)
    {
        var connection = await gateway.RestoreAsync(ct).ConfigureAwait(false);
        return connection == null ? null : new Session(connection);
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
        active.Close();
        return active.Connection.DisconnectAsync(preserveRememberedSession, ct);
    }
}
