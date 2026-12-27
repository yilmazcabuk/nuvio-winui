using Nuvio.Domain.Tracking;

namespace Nuvio.Application.Tracking;

public sealed record TrackingChallenge(Tracker Provider, string ClientId, string Secret, string DeviceCode,
    string UserCode, string VerificationUrl, long ExpiresAt, int IntervalSeconds)
{
    public override string ToString() => Provider.ToString();
}

public enum TrackingFailure { Unavailable, InvalidResponse, Expired, RateLimited, Rejected, InvalidInput, Storage }
public sealed class TrackingException(TrackingFailure reason, int retrySeconds = 0) : Exception("Tracker request failed.")
{
    public TrackingFailure Reason { get; } = reason;
    public int RetrySeconds { get; } = retrySeconds;
}

public interface ITrackingStore
{
    Task<TrackingData> ReadAsync(CancellationToken ct);
    Task SaveAsync(TrackingData state, CancellationToken ct);
}

public interface ITrackingRemote
{
    Task<TrackingChallenge> BeginAsync(Tracker provider, string clientId, string secret, CancellationToken ct);
    Task<TrackingAccount?> PollAsync(TrackingChallenge challenge, CancellationToken ct);
    Task<TrackingAccount> RenewAsync(TrackingAccount account, CancellationToken ct);
    Task RevokeAsync(TrackingAccount account, CancellationToken ct);
    Task<TrackingSnapshot> ReadAsync(TrackerState current, CancellationToken ct);
    Task SendAsync(TrackingAccount account, TrackingEdit edit, CancellationToken ct);
}
