using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Tracking;

namespace Nuvio.Application.Tracking;

public sealed record TrackingConnection(string Name, bool Reports, int Pending, TrackingSnapshot View, string[] HiddenLists);

/// <summary>One instance per local profile. Network requests never hold the profile's storage lock.</summary>
public sealed partial class TrackingService(ITrackingStore store, ITrackingRemote remote, int slot, TimeProvider clock) : IDisposable
{
    private readonly SemaphoreSlim storage = new(1, 1);
    private readonly Dictionary<Tracker, SemaphoreSlim> gates = Enum.GetValues<Tracker>().ToDictionary(p => p, _ => new SemaphoreSlim(1, 1));
    private readonly CancellationTokenSource lifetime = new();
    private readonly Lock selection = new();
    private CancellationTokenSource refresh = new();
    private volatile TrackingData data = TrackingData.Empty;
    private volatile bool loaded;
    private long Now => clock.GetUtcNow().ToUnixTimeMilliseconds();

    public Tracker? Source => data.Source;
    public IReadOnlyList<LibraryTitle> Library => Source is { } p && Connection(p) is { } view
        ? view.View.Lists.SelectMany(l => l.Titles).DistinctBy(t => (t.Id, t.Series)).Select(t => t.CatalogTitle()).ToArray()
        : [];

    public TrackingConnection? Connection(Tracker provider) => data.Find(provider) is { } a
        ? new(a.Account.Name, a.ReportPlayback, a.Pending.Length, TrackingProjection.Display(a, Now), a.HiddenLists) : null;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        using var work = Link(ct);
        await storage.WaitAsync(work.Token).ConfigureAwait(false);
        try
        {
            if (loaded) return;
            var saved = await store.ReadAsync(work.Token).ConfigureAwait(false);
            work.Token.ThrowIfCancellationRequested();
            data = saved;
            loaded = true;
        }
        finally { storage.Release(); }
    }

    private CancellationTokenSource Link(CancellationToken ct) =>
        CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, ct);

    private async Task ChangeAsync(Func<TrackingData, TrackingData> update, CancellationToken ct)
    {
        using var work = Link(ct);
        await InitializeAsync(work.Token).ConfigureAwait(false);
        await storage.WaitAsync(work.Token).ConfigureAwait(false);
        try
        {
            work.Token.ThrowIfCancellationRequested();
            var next = update(data);
            if (ReferenceEquals(next, data)) return;
            await store.SaveAsync(next, work.Token).ConfigureAwait(false);
            data = next;
        }
        finally { storage.Release(); }
    }

    private Task UpdateAsync(TrackerState state, Func<TrackerState, TrackerState> apply, CancellationToken ct) =>
        ChangeAsync(current => current.With(apply(Require(current, state))), ct);

    private static TrackerState Require(TrackingData current, TrackerState state) =>
        current.Find(state.Provider) is { } latest && latest.Connection == state.Connection
            ? latest : throw new OperationCanceledException();

    public async Task ConnectAsync(Tracker provider, string clientId, string secret, Action<string, string> display,
        CancellationToken ct = default)
    {
        using var work = Link(ct);
        await InitializeAsync(work.Token).ConfigureAwait(false);
        var gate = gates[provider];
        await gate.WaitAsync(work.Token).ConfigureAwait(false);
        try
        {
            if (data.Find(provider) != null) throw new TrackingException(TrackingFailure.InvalidInput);
            var challenge = await remote.BeginAsync(provider, clientId.Trim(), secret.Trim(), work.Token).ConfigureAwait(false);
            work.Token.ThrowIfCancellationRequested();
            display(challenge.UserCode, challenge.VerificationUrl);
            var interval = Math.Clamp(challenge.IntervalSeconds, 1, 60);
            while (Now < challenge.ExpiresAt)
            {
                await Task.Delay(TimeSpan.FromSeconds(interval), clock, work.Token).ConfigureAwait(false);
                if (Now >= challenge.ExpiresAt) break;
                TrackingAccount? account;
                try { account = await remote.PollAsync(challenge, work.Token).ConfigureAwait(false); }
                catch (TrackingException ex) when (ex.Reason == TrackingFailure.RateLimited)
                {
                    interval = Math.Max(interval + 5, ex.RetrySeconds);
                    if (interval > 120) throw;
                    continue;
                }
                if (account == null) continue;
                if (account.Provider != provider) throw new TrackingException(TrackingFailure.InvalidResponse);
                await ChangeAsync(current => current.With(new(Guid.NewGuid(), account, false,
                    TrackingSnapshot.Empty, [], [], [])), work.Token).ConfigureAwait(false);
                return;
            }
            throw new TrackingException(TrackingFailure.Expired);
        }
        finally { gate.Release(); }
    }

    public async Task DisconnectAsync(Tracker provider, CancellationToken ct = default)
    {
        CancelRefresh();
        var previous = data.Find(provider);
        if (previous == null) return;
        await ChangeAsync(current =>
        {
            Require(current, previous);
            return new(current.Source == provider ? null : current.Source,
                current.Accounts.Where(a => a.Provider != provider).ToArray());
        }, ct).ConfigureAwait(false);
        using var work = Link(ct);
        try { await remote.RevokeAsync(previous.Account, work.Token).ConfigureAwait(false); }
        catch (TrackingException) { /* The local session has already been forgotten. */ }
    }

    public Task SetSourceAsync(Tracker? provider, CancellationToken ct = default)
    {
        CancelRefresh();
        return ChangeAsync(current =>
        {
            if (provider.HasValue && current.Find(provider.Value) == null) throw new TrackingException(TrackingFailure.InvalidInput);
            return current with { Source = provider };
        }, ct);
    }

    public Task SetReportingAsync(Tracker provider, bool enabled, CancellationToken ct = default) =>
        UpdateAsync(Connected(provider), a => a with { ReportPlayback = enabled }, ct);

    public Task SetListHiddenAsync(Tracker provider, string id, bool hide, CancellationToken ct = default) =>
        UpdateAsync(Connected(provider), a => a with
        {
            HiddenLists = hide ? a.HiddenLists.Append(id).Distinct().ToArray() : a.HiddenLists.Where(k => k != id).ToArray()
        }, ct);

    private TrackerState Connected(Tracker provider) =>
        data.Find(provider) ?? throw new TrackingException(TrackingFailure.InvalidInput);

    private void CancelRefresh()
    {
        CancellationTokenSource previous;
        lock (selection) { previous = refresh; refresh = new(); }
        previous.Cancel();
        previous.Dispose();
    }

    public TrackingPlayback StartPlayback(PlaybackSession session) => new(this, session);

    public void Dispose()
    {
        lifetime.Cancel();
        CancelRefresh();
        data = TrackingData.Empty;
    }
}
