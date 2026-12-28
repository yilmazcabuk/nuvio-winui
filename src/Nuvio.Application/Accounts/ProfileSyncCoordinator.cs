namespace Nuvio.Application.Accounts;

/// <summary>One ordered pass. Only the requested flags in reconcile need fresh snapshots.</summary>
public interface IProfileSync
{
    Task<ProfileSyncResult> SyncAsync(ProfileResources requested, ProfileResources reconcile, CancellationToken ct);
}

/// <summary>A single profile's current and queued sync passes. No queue or errors survive a profile switch.</summary>
public sealed class ProfileSyncCoordinator(IProfileSync service, CancellationToken lifetime, TimeProvider clock)
{
    private sealed class Pass
    {
        public ProfileResources Requested;
        public ProfileResources Reconcile;
        public readonly TaskCompletionSource<ProfileSyncResult?> Completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly Lock gate = new();
    private static readonly TimeSpan SnapshotInterval = TimeSpan.FromMinutes(30);
    private long? librarySnapshot;
    private long? historySnapshot;
    private Pass? pending;
    private TaskCompletionSource? idle;
    private ProfileResources failed;
    private bool retired;

    /// <summary>
    /// The first caller in each pass receives its changes and all outstanding failures. Further callers merged into
    /// the same queued pass receive null. A change that arrives during a running pass always triggers another pass.
    /// </summary>
    public Task<ProfileSyncResult?> RequestAsync(ProfileResources resources = ProfileResources.All, bool reconcile = false) =>
        Enqueue(resources, reconcile, observeMerged: false);

    /// <summary>
    /// Reconcile and await the pass containing the user's request, even when a background edit queued it first.
    /// A joining caller receives outstanding failures only. The owner handles changes and profile retirement.
    /// </summary>
    public Task<ProfileSyncResult?> RequestManualAsync(ProfileResources resources = ProfileResources.All) =>
        Enqueue(resources, reconcile: true, observeMerged: true);

    private Task<ProfileSyncResult?> Enqueue(ProfileResources resources, bool reconcile, bool observeMerged)
    {
        if ((resources & ~ProfileResources.All) != 0) throw new ArgumentOutOfRangeException(nameof(resources));
        Pass first;
        lock (gate)
        {
            if (lifetime.IsCancellationRequested) return Task.FromCanceled<ProfileSyncResult?>(lifetime);
            if (retired || resources == ProfileResources.None) return Task.FromResult<ProfileSyncResult?>(null);
            var merged = pending != null;
            var work = pending ??= new Pass();
            work.Requested |= resources;
            if (reconcile) work.Reconcile |= resources;
            if (merged) return observeMerged ? ObserveAsync(work.Completion.Task) : Task.FromResult<ProfileSyncResult?>(null);
            if (idle != null) return work.Completion.Task;

            idle = new(TaskCreationOptions.RunContinuationsAsynchronously);
            first = work;
            pending = null;
        }

        _ = RunAsync(first);
        return first.Completion.Task;
    }

    private static async Task<ProfileSyncResult?> ObserveAsync(Task<ProfileSyncResult?> completion)
    {
        var result = await completion.ConfigureAwait(false);
        return result is { ProfileRetired: false } ? new(ProfileResources.None, result.Failed) : null;
    }

    /// <summary>After cancelling the profile, await any in-flight persistence before releasing its services.</summary>
    public Task WhenIdleAsync()
    {
        lock (gate) return idle?.Task ?? Task.CompletedTask;
    }

    // Native event IDs are allocated before commit and shared across profiles. A late commit can fall
    // behind a saved cursor, and a gap alone proves nothing. Repair on first use and periodically on
    // demand. Only the ordered worker updates these clocks, so queued callers share a successful repair.
    private async Task<ProfileSyncResult> SyncPassAsync(Pass work)
    {
        var started = clock.GetTimestamp();
        var reconcile = work.Reconcile;
        if (Due(librarySnapshot)) reconcile |= work.Requested & ProfileResources.Library;
        if (Due(historySnapshot)) reconcile |= work.Requested & ProfileResources.History;
        var result = await service.SyncAsync(work.Requested, reconcile, lifetime).ConfigureAwait(false);
        if (reconcile.HasFlag(ProfileResources.Library))
            librarySnapshot = result.Failed.HasFlag(ProfileResources.Library) ? null : started;
        if (reconcile.HasFlag(ProfileResources.History))
            historySnapshot = result.Failed.HasFlag(ProfileResources.History) ? null : started;
        return result;

        bool Due(long? last) => last == null || clock.GetElapsedTime(last.Value, started) >= SnapshotInterval;
    }

    private async Task RunAsync(Pass work)
    {
        while (true)
        {
            try
            {
                lifetime.ThrowIfCancellationRequested();
                var result = await SyncPassAsync(work).ConfigureAwait(false);
                lifetime.ThrowIfCancellationRequested();
                failed = (failed & ~work.Requested) | (result.Failed & work.Requested);
                if (result.ProfileRetired)
                {
                    lock (gate) retired = true;
                }
                work.Completion.TrySetResult(new(result.Changed & work.Requested, failed) { ProfileRetired = result.ProfileRetired });
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
                work.Completion.TrySetCanceled(lifetime);
            }
            catch (Exception error)
            {
                // Unexpected faults belong to their caller and must not strand a queued edit.
                work.Completion.TrySetException(error);
            }

            lock (gate)
            {
                if (lifetime.IsCancellationRequested)
                {
                    pending?.Completion.TrySetCanceled(lifetime);
                    pending = null;
                }
                else if (retired)
                {
                    pending?.Completion.TrySetResult(null);
                    pending = null;
                }
                if (pending == null)
                {
                    idle!.TrySetResult();
                    idle = null;
                    return;
                }
                work = pending;
                pending = null;
            }
            // Even a synchronous backend that requests more work cannot monopolize the caller's thread.
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        }
    }
}
