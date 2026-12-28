using System.Collections.Concurrent;
using Nuvio.Application.Accounts;
using static Nuvio.Application.Accounts.ProfileResources;

namespace Nuvio.Tests.Accounts;

public sealed class ProfileSyncCoordinatorTests
{
    private const ProfileResources Library = ProfileResources.Library;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public void Advance(int minutes) => ticks += TimeSpan.FromMinutes(minutes).Ticks;
    }

    private sealed record Call(ProfileResources Requested, ProfileResources Reconcile, CancellationToken Lifetime)
    {
        public TaskCompletionSource<ProfileSyncResult> Reply { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Complete(ProfileResources changed = None, ProfileResources failed = None, bool retired = false) =>
            Reply.SetResult(new(changed, failed) { ProfileRetired = retired });
    }

    private sealed class ControlledSync : IProfileSync
    {
        private readonly ConcurrentQueue<Call> calls = new();
        private readonly SemaphoreSlim arrived = new(0);
        private int active;
        public int Count { get; private set; }

        public async Task<ProfileSyncResult> SyncAsync(ProfileResources requested, ProfileResources reconcile, CancellationToken ct)
        {
            Assert.Equal(1, Interlocked.Increment(ref active));
            try
            {
                var call = new Call(requested, reconcile, ct);
                Count++;
                calls.Enqueue(call);
                arrived.Release();
                // Simulates a commit that must finish even after the lifetime has been cancelled.
                return await call.Reply.Task.WaitAsync(Timeout);
            }
            finally { Interlocked.Decrement(ref active); }
        }

        public async Task<Call> NextAsync()
        {
            Assert.True(await arrived.WaitAsync(Timeout));
            Assert.True(calls.TryDequeue(out var call));
            return call;
        }
    }

    [Fact]
    public async Task ANewProfileRepairsEachCursorOnlyWhenItsResourceIsRequested()
    {
        var remote = new ControlledSync();
        var sync = new ProfileSyncCoordinator(remote, default, new Clock());
        foreach (var (requested, expected) in new[]
        {
            (Preferences, None), (Library, Library), (Library, None), (All, History), (All, None)
        })
        {
            var task = sync.RequestAsync(requested);
            var call = await remote.NextAsync();
            Assert.Equal(requested, call.Requested);
            Assert.Equal(expected, call.Reconcile);
            call.Complete();
            await task;
        }

        var reopened = new ProfileSyncCoordinator(remote, default, new Clock());
        var fresh = reopened.RequestAsync();
        var afterSwitch = await remote.NextAsync();
        Assert.Equal(Library | History, afterSwitch.Reconcile);
        afterSwitch.Complete();
        await fresh;
    }

    [Fact]
    public async Task LongSessionsRepairOnlyDueOrFailedSnapshotsWithoutBackgroundTraffic()
    {
        var clock = new Clock();
        var remote = new ControlledSync();
        var sync = new ProfileSyncCoordinator(remote, default, clock);
        async Task Pass(ProfileResources requested, ProfileResources expected, bool manual = false,
            ProfileResources failed = None)
        {
            var task = sync.RequestAsync(requested, manual);
            var call = await remote.NextAsync();
            Assert.Equal(expected, call.Reconcile);
            call.Complete(failed: failed);
            await task;
        }
        await Pass(All, Library | History, failed: History);
        await Pass(All, History);
        clock.Advance(20);
        await Pass(History, History, manual: true);
        clock.Advance(9);
        await Pass(All, None);
        clock.Advance(1);
        Assert.Equal(4, remote.Count);
        await Pass(History, None);
        await Pass(All, Library);
        clock.Advance(20);
        await Pass(All, History);
        await Pass(All, None);
    }

    [Fact]
    public async Task ConcurrentRequestsMergeIntoOneFollowUpWithOnlyTheRequestedReconciliations()
    {
        var remote = new ControlledSync();
        var sync = new ProfileSyncCoordinator(remote, default, new Clock());
        var first = sync.RequestAsync(Library);
        var active = await remote.NextAsync();
        Assert.Equal(Library, active.Requested);
        var waiting = sync.WhenIdleAsync();
        var requests = new ConcurrentBag<Task<ProfileSyncResult?>>();
        Parallel.For(0, 256, n =>
        {
            requests.Add(n % 2 == 0 ? sync.RequestAsync(Library | Addons)
                : sync.RequestAsync(History | Preferences, reconcile: true));
        });
        Assert.Equal(1, remote.Count);
        Assert.False(waiting.IsCompleted);
        active.Complete(Library);
        Assert.Equal(new ProfileSyncResult(Library, None), await first.WaitAsync(Timeout));
        var next = await remote.NextAsync();
        Assert.Equal(Library | History | Preferences | Addons, next.Requested);
        Assert.Equal(History | Preferences, next.Reconcile);
        Assert.Equal(1, requests.Count(task => !task.IsCompleted));
        next.Complete(History);
        var results = await Task.WhenAll(requests).WaitAsync(Timeout);
        Assert.Equal(new ProfileSyncResult(History, None), Assert.Single(results.OfType<ProfileSyncResult>()));
        await waiting.WaitAsync(Timeout);
        Assert.Equal(2, remote.Count);
    }

    [Fact]
    public async Task ManualSyncOwnsItsChangesWhenItStartsThePass()
    {
        var remote = new ControlledSync();
        var sync = new ProfileSyncCoordinator(remote, default, new Clock());
        var manual = sync.RequestManualAsync();
        var call = await remote.NextAsync();
        Assert.Equal(All, call.Requested);
        Assert.Equal(All, call.Reconcile);
        call.Complete(Library, Plugins);
        Assert.Equal(new ProfileSyncResult(Library, Plugins), await manual.WaitAsync(Timeout));
    }

    [Fact]
    public async Task ManualSyncJoinsTheQueuedPassAndReportsItsFailuresWithoutReplayingChanges()
    {
        var remote = new ControlledSync();
        var sync = new ProfileSyncCoordinator(remote, default, new Clock());
        var running = sync.RequestAsync(Plugins);
        var active = await remote.NextAsync();
        var queued = sync.RequestAsync(Preferences);
        var manual = sync.RequestManualAsync(History);
        Assert.Null(await sync.RequestAsync(Addons));
        Assert.False(manual.IsCompleted);
        active.Complete(failed: Plugins);
        await running.WaitAsync(Timeout);
        var pass = await remote.NextAsync();
        Assert.Equal(Preferences | History | Addons, pass.Requested);
        Assert.Equal(History, pass.Reconcile);
        Assert.False(manual.IsCompleted);
        pass.Complete(Preferences, History);
        Assert.Equal(new ProfileSyncResult(Preferences, Plugins | History), await queued.WaitAsync(Timeout));
        Assert.Equal(new ProfileSyncResult(None, Plugins | History), await manual.WaitAsync(Timeout));
        await sync.WhenIdleAsync().WaitAsync(Timeout);
        Assert.Equal(2, remote.Count);
    }

    [Fact]
    public async Task OnlyThePassOwnerReceivesRetirementWhenManualSyncJoins()
    {
        var remote = new ControlledSync();
        var sync = new ProfileSyncCoordinator(remote, default, new Clock());
        var running = sync.RequestAsync(History);
        var active = await remote.NextAsync();
        var queued = sync.RequestAsync(Preferences);
        var manual = sync.RequestManualAsync();
        active.Complete();
        await running.WaitAsync(Timeout);
        var pass = await remote.NextAsync();
        Assert.Equal(All, pass.Reconcile);
        pass.Complete(failed: Preferences, retired: true);
        Assert.True((await queued.WaitAsync(Timeout))!.ProfileRetired);
        Assert.Null(await manual.WaitAsync(Timeout));
        Assert.Null(await sync.RequestManualAsync());
    }

    [Fact]
    public async Task AContinuousStreamReportsEachPassBeforeProcessingTheNextAndKeepsTheFinalEdit()
    {
        var remote = new ControlledSync();
        var sync = new ProfileSyncCoordinator(remote, default, new Clock());
        var task = sync.RequestAsync(History);
        for (int i = 0; i < 50; i++)
        {
            var call = await remote.NextAsync();
            Assert.Equal(History, call.Requested);
            var next = sync.RequestAsync(i == 49 ? Library : History);
            call.Complete(History);
            Assert.Equal(History, (await task.WaitAsync(Timeout))!.Changed);
            task = next;
        }
        var final = await remote.NextAsync();
        Assert.Equal(Library, final.Requested);
        final.Complete(Library);
        Assert.Equal(Library, (await task.WaitAsync(Timeout))!.Changed);
        await sync.WhenIdleAsync().WaitAsync(Timeout);
        Assert.Equal(51, remote.Count);
    }

    [Fact]
    public async Task ATargetedSuccessClearsOnlyThatResourcesFailureAcrossIdlePeriods()
    {
        var remote = new ControlledSync();
        var sync = new ProfileSyncCoordinator(remote, default, new Clock());
        var task = sync.RequestAsync();
        (await remote.NextAsync()).Complete(History, Preferences | Plugins);
        Assert.Equal(Preferences | Plugins, (await task.WaitAsync(Timeout))!.Failed);
        await sync.WhenIdleAsync().WaitAsync(Timeout);

        task = sync.RequestAsync(Library);
        var library = await remote.NextAsync();
        var retry = sync.RequestAsync(Preferences);
        library.Complete(Library, Library);
        Assert.Equal(Preferences | Plugins | Library, (await task.WaitAsync(Timeout))!.Failed);
        (await remote.NextAsync()).Complete(Preferences);
        Assert.Equal(Library | Plugins, (await retry.WaitAsync(Timeout))!.Failed);

        task = sync.RequestAsync(Library | Plugins);
        (await remote.NextAsync()).Complete();
        Assert.Equal(None, (await task.WaitAsync(Timeout))!.Failed);
    }

    [Fact]
    public async Task CancellationSuppressesLateResultsDrainsTheWriterAndDropsQueuedRequests()
    {
        using var profile = new CancellationTokenSource();
        var remote = new ControlledSync();
        var sync = new ProfileSyncCoordinator(remote, profile.Token, new Clock());
        var active = sync.RequestAsync();
        var call = await remote.NextAsync();
        var queued = sync.RequestAsync(All, true);
        var manual = sync.RequestManualAsync();
        profile.Cancel();
        Assert.True(call.Lifetime.IsCancellationRequested);
        var idle = sync.WhenIdleAsync();
        Assert.False(idle.IsCompleted);
        call.Complete(All);
        await idle.WaitAsync(Timeout);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manual);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sync.RequestAsync());
        Assert.Equal(1, remote.Count);
    }

    [Fact]
    public async Task AConfirmedSlotChangeRetiresOnlyItsCoordinator()
    {
        var oldRemote = new ControlledSync();
        var old = new ProfileSyncCoordinator(oldRemote, default, new Clock());
        var stale = old.RequestAsync();
        var active = await oldRemote.NextAsync();
        var queued = old.RequestAsync(History);
        active.Complete(Preferences, Preferences, retired: true);
        Assert.True((await stale.WaitAsync(Timeout))!.ProfileRetired);
        Assert.Null(await queued.WaitAsync(Timeout));
        Assert.Null(await old.RequestAsync());
        Assert.Equal(1, oldRemote.Count);

        var nextRemote = new ControlledSync();
        var next = new ProfileSyncCoordinator(nextRemote, default, new Clock());
        var fresh = next.RequestAsync(History);
        (await nextRemote.NextAsync()).Complete(History);
        Assert.Equal(new ProfileSyncResult(History, None), await fresh.WaitAsync(Timeout));
    }

    [Fact]
    public async Task UnexpectedBackendFaultCannotWedgeTheNextPass()
    {
        var remote = new ControlledSync();
        var sync = new ProfileSyncCoordinator(remote, default, new Clock());
        Assert.Null(await sync.RequestAsync(None));
        var failed = sync.RequestAsync(History);
        var active = await remote.NextAsync();
        var retry = sync.RequestAsync(History);
        active.Reply.SetException(new InvalidOperationException());
        await Assert.ThrowsAsync<InvalidOperationException>(() => failed);
        (await remote.NextAsync()).Complete(History);
        Assert.Equal(History, (await retry.WaitAsync(Timeout))!.Changed);
        await sync.WhenIdleAsync().WaitAsync(Timeout);
    }
}
