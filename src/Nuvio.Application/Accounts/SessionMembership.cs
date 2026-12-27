using Nuvio.Domain.Membership;

namespace Nuvio.Application.Accounts;

public interface IMembershipRemote
{
    Task<MemberAccess> ReadMembershipAsync(CancellationToken ct);
    event Action? Invalidated;
}

/// <summary>Verification is scoped to one login. Expiry, revocation and sign-out notify UI subscribers.</summary>
public sealed class SessionMembership
{
    private readonly IMembershipRemote remote;
    private readonly TimeProvider clock;
    private readonly Lock gate = new();
    private long generation;
    private bool closed;
    private MemberAccess? access;
    private DateTimeOffset verifiedAt;
    private DateTimeOffset validUntil;
    private ITimer? expiration;
    public event Action? Changed;

    internal SessionMembership(IMembershipRemote remote, TimeProvider clock)
    {
        this.remote = remote;
        this.clock = clock;
        remote.Invalidated += Close;
    }

    public bool Allows(CosmeticEntitlement value)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            return now >= verifiedAt && now < validUntil && access?.Allows(value, now) == true;
        }
    }

    public async Task<MembershipOverview> RefreshAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        long revision;
        lock (gate)
        {
            if (closed) throw new AccountException("Sign in again.");
            revision = ++generation;
        }
        MemberAccess result;
        try { result = await remote.ReadMembershipAsync(ct).ConfigureAwait(false); }
        catch (AccountException)
        {
            lock (gate)
            {
                if (revision != generation) throw;
                Clear();
            }
            Changed?.Invoke();
            throw;
        }

        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            if (revision != generation) throw new AccountException("Membership has changed. Try again.");
            Clear();
            verifiedAt = clock.GetUtcNow();
            validUntil = result.Overview.VerificationDeadline(verifiedAt);
            if (validUntil > verifiedAt)
            {
                access = result;
                expiration = clock.CreateTimer(Expire, result, validUntil - verifiedAt, Timeout.InfiniteTimeSpan);
            }
        }
        Changed?.Invoke();
        return result.Overview;
    }

    private void Expire(object? state)
    {
        lock (gate)
        {
            if (!ReferenceEquals(access, state)) return;
            Clear();
        }
        Changed?.Invoke();
    }

    internal void Close()
    {
        lock (gate)
        {
            if (closed) return;
            closed = true;
            generation++;
            Clear();
            remote.Invalidated -= Close;
        }
        Changed?.Invoke();
    }

    private void Clear()
    {
        access = null;
        expiration?.Dispose();
        expiration = null;
    }
}
