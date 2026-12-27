using Nuvio.Application.Tracking;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Tracking;
using Nuvio.Infrastructure.Tracking;
using Nuvio.Windows.Accounts;

namespace Nuvio.Tests.Tracking;

public sealed class TrackingTests
{
    private static readonly TrackingTitle Film = new("tt1234567", "A film", false);
    private static readonly TrackingSnapshot Initial = new([new("watchlist", "Watchlist", true, [])], [], []);
    private static readonly PlaybackSession Session = new(1, Film.Id, "session", Film.Name) { IsCatalog = true };
    private static TrackerState State(Tracker provider, bool report = true) => new(Guid.NewGuid(),
        new(provider, "test-client", "secret", "test-access", "refresh", long.MaxValue, "123", "Tester"),
        report, Initial, [], [], []);

    [Fact]
    public async Task SwitchingSourceCancelsEvenAnUncooperativeOldRefresh()
    {
        var store = new Memory(State(Tracker.Trakt), State(Tracker.Simkl));
        var started = Signal();
        var resume = Signal();
        var remote = new Remote
        {
            Read = async (_, ct) =>
            {
                started.SetResult();
                await resume.Task;
                Assert.True(ct.IsCancellationRequested);
                return new([new("stale", "Old", true, [Film])], [], []);
            }
        };
        using var service = new TrackingService(store, remote, 1, TimeProvider.System);
        await service.InitializeAsync();
        var fetching = service.RefreshAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await service.SetSourceAsync(Tracker.Simkl);
        resume.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetching);
        Assert.Empty(service.Library);
        Assert.Equal(Initial, store.Current.Find(Tracker.Trakt)!.Snapshot);
    }

    [Fact]
    public async Task ReportsAreOptInDeduplicatedProfileScopedAndIsolated()
    {
        var store = new Memory(State(Tracker.Trakt), State(Tracker.Simkl), State(Tracker.MdbList, false));
        var remote = new Remote { Send = (a, _) => a.Provider == Tracker.Simkl ?
            Task.FromException(new TrackingException(TrackingFailure.Unavailable)) : Task.CompletedTask };
        using var service = new TrackingService(store, remote, 1, TimeProvider.System);
        await service.InitializeAsync();
        foreach (var sample in new[] { Session with { ProfileId = 2 }, Session with { IsCatalog = false },
                     Session with { ParentMetaId = "https://invalid.test/private" } })
        {
            await using var other = service.StartPlayback(sample);
            other.Update(5_000, 100_000, false, false);
        }
        Assert.Empty(remote.Calls);
        var playback = service.StartPlayback(Session);
        playback.Update(1_000, 100_000, true, false);
        playback.Update(1_000, 100_000, false, false);
        playback.Update(2_000, 100_000, false, false);
        playback.Seek();
        playback.Seek();
        playback.Update(45_000, 100_000, false, false);
        playback.Update(46_000, 100_000, true, false);
        playback.Update(46_000, 100_000, true, false);
        playback.Update(46_000, 100_000, false, false);
        playback.Update(99_000, 100_000, false, true);
        await playback.DisposeAsync();
        await playback.DisposeAsync();
        Assert.Equal("Start Stop Start Pause Start Stop", remote.Actions(Tracker.Trakt));
        Assert.Equal("Start Pause Start Stop", remote.Actions(Tracker.Simkl));
        Assert.Equal("", remote.Actions(Tracker.MdbList));
    }

    [Fact]
    public async Task DelayedListReceiptCannotAcknowledgeANewerRemoval()
    {
        var store = new Memory(State(Tracker.Trakt));
        var blocked = Signal();
        var release = Signal();
        var remote = new Remote
        {
            Send = async (_, e) =>
            {
                if (e.Action == TrackingAction.Add) { blocked.SetResult(); await release.Task; }
                else throw new TrackingException(TrackingFailure.Unavailable);
            }
        };
        using var service = new TrackingService(store, remote, 1, TimeProvider.System);
        await service.InitializeAsync();
        var adding = service.EditAsync(Tracker.Trakt, Film, TrackingAction.Add, "watchlist");
        await blocked.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Single(service.Library);
        var removing = service.EditAsync(Tracker.Trakt, Film, TrackingAction.Remove, "watchlist");
        Assert.Empty(service.Library);
        release.SetResult();
        await adding;
        await Assert.ThrowsAsync<TrackingException>(() => removing);
        Assert.Equal(TrackingAction.Remove, Assert.Single(store.Current.Accounts.Single().Pending).Action);
        using var restarted = new TrackingService(store, new Remote(), 1, TimeProvider.System);
        await restarted.InitializeAsync();
        Assert.Empty(restarted.Library);
        await restarted.RefreshAsync();
        Assert.Empty(store.Current.Accounts.Single().Pending);
    }

    [Fact]
    public async Task SimklLatestOfflineStatusSupersedesEarlierEditsBeforeRetry()
    {
        var initial = State(Tracker.Simkl) with
        {
            Snapshot = new([new("watching", "Watching", true, [Film]), new("hold", "On hold", true, [])], [], []),
            Optimistic = [new(Film, 48, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())]
        };
        var store = new Memory(initial);
        var remote = new Remote
        {
            Send = (_, _) => throw new TrackingException(TrackingFailure.Unavailable),
            Read = (_, _) => Task.FromResult(initial.Snapshot)
        };
        using var service = new TrackingService(store, remote, 1, TimeProvider.System);
        await service.InitializeAsync();
        await Assert.ThrowsAsync<TrackingException>(() =>
            service.EditAsync(Tracker.Simkl, Film, TrackingAction.Add, "hold"));
        var held = service.Connection(Tracker.Simkl)!.View;
        Assert.Empty(held.Playback);
        Assert.Equal(Film, Assert.Single(held.Hidden!));
        await Assert.ThrowsAsync<TrackingException>(() =>
            service.EditAsync(Tracker.Simkl, Film, TrackingAction.Add, "watching"));
        Assert.Equal("watching", Assert.Single(store.Current.Accounts.Single().Pending).ListId);
        // The requested state was already present. No stale hold must replay after this confirmation.
        await service.RefreshAsync();
        Assert.Empty(store.Current.Accounts.Single().Pending);
        Assert.Equal(Film, Assert.Single(service.Connection(Tracker.Simkl)!.View.Playback).Title);
        var hidden = initial.Snapshot with { Hidden = [Film] };
        Assert.Empty(TrackingProjection.Received(initial, hidden, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).Optimistic);
    }

    [Fact]
    public async Task UnauthorizedReadRenewsOnceAndPersistsBeforeRetry()
    {
        var store = new Memory(State(Tracker.Trakt));
        var remote = new Remote
        {
            Read = (state, _) =>
            {
                if (state.Account.Access == "test-access") throw new TrackingException(TrackingFailure.Expired);
                Assert.Equal("new-token", store.Current.Accounts.Single().Account.Access);
                return Task.FromResult(Initial);
            }
        };
        using var service = new TrackingService(store, remote, 1, TimeProvider.System);
        await service.InitializeAsync();
        await service.RefreshAsync();
        Assert.Equal(1, remote.Renewals);
        await service.DisconnectAsync(Tracker.Trakt);
        Assert.Empty(store.Current.Accounts);
        Assert.Null(service.Source);
    }

    [Fact]
    public void PendingPlaybackExpiresAfterThreeMinutesOrConfirmation()
    {
        var state = State(Tracker.Trakt) with { Optimistic = [new(Film, 35, 1_000)] };
        Assert.Single(TrackingProjection.Display(state, 180_999).Playback);
        Assert.Empty(TrackingProjection.Display(state, 181_000).Playback);
        Assert.Empty(TrackingProjection.Received(state, Initial with { Playback = [new(Film, 35, 1_010)] }, 1_010).Optimistic);
    }

    [Fact]
    public async Task EncryptedProfileStorageRejectsCorruptionAndSeparatesProfiles()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new ProtectedTrackingStore(dir.FullName, DpapiProtector.Protect, DpapiProtector.Unprotect);
            var state = new TrackingData(Tracker.Trakt, [State(Tracker.Trakt)]);
            await store.SaveAsync(state, default);
            var file = Assert.Single(dir.GetFiles());
            Assert.DoesNotContain("test-access", await File.ReadAllTextAsync(file.FullName));
            Assert.Equal(state.Accounts.Single().Account, (await store.ReadAsync(default)).Accounts.Single().Account);
            var other = new ProtectedTrackingStore(Path.Combine(dir.FullName, "other"), DpapiProtector.Protect, DpapiProtector.Unprotect);
            Assert.Empty((await other.ReadAsync(default)).Accounts);
            await File.WriteAllBytesAsync(file.FullName, [1, 2, 3]);
            await Assert.ThrowsAsync<TrackingException>(() => store.ReadAsync(default));
        }
        finally { dir.Delete(true); }
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Memory(params TrackerState[] states) : ITrackingStore
    {
        public TrackingData Current { get; private set; } = new(states[0].Provider, states);
        public Task<TrackingData> ReadAsync(CancellationToken ct) => Task.FromResult(Current);
        public Task SaveAsync(TrackingData state, CancellationToken ct)
        {
            Current = state;
            return Task.CompletedTask;
        }
    }

    private sealed class Remote : ITrackingRemote
    {
        public List<(Tracker Provider, TrackingAction Action)> Calls { get; } = [];
        public int Renewals;
        public string Actions(Tracker provider) => string.Join(" ", Calls.Where(c => c.Provider == provider).Select(c => c.Action));
        public Func<TrackingAccount, TrackingEdit, Task> Send { get; init; } = (_, _) => Task.CompletedTask;
        public Func<TrackerState, CancellationToken, Task<TrackingSnapshot>> Read { get; init; } = (_, _) => Task.FromResult(Initial);
        public Task<TrackingSnapshot> ReadAsync(TrackerState current, CancellationToken ct) => Read(current, ct);
        public Task SendAsync(TrackingAccount account, TrackingEdit edit, CancellationToken ct)
        {
            lock (Calls) Calls.Add((account.Provider, edit.Action));
            return Send(account, edit);
        }
        public Task<TrackingAccount> RenewAsync(TrackingAccount account, CancellationToken ct)
        {
            Renewals++;
            return Task.FromResult(account with { Access = "new-token" });
        }
        public Task RevokeAsync(TrackingAccount account, CancellationToken ct) => Task.CompletedTask;
        public Task<TrackingChallenge> BeginAsync(Tracker provider, string id, string secret, CancellationToken ct) => throw new NotSupportedException();
        public Task<TrackingAccount?> PollAsync(TrackingChallenge challenge, CancellationToken ct) => throw new NotSupportedException();
    }
}
