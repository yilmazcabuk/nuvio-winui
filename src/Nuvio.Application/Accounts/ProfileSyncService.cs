using Nuvio.Application.Library;
using Nuvio.Application.Playback;
using Nuvio.Application.Settings;

namespace Nuvio.Application.Accounts;

[Flags]
public enum ProfileResources
{
    None = 0,
    Preferences = 1,
    Library = 2,
    History = 4,
    All = Preferences | Library | History
}

public sealed record ProfileSyncResult(ProfileResources Changed, ProfileResources Failed);

/// <summary>Preferences precede content. Independent collections can recover even if one endpoint is offline.</summary>
public sealed class ProfileSyncService(ProfileSettingsService settings, SavedLibraryService library, HistorySyncService history)
{
    public async Task<ProfileSyncResult> SyncAsync(ProfileResources requested, bool reconcile, CancellationToken ct)
    {
        var changed = ProfileResources.None;
        var failed = ProfileResources.None;
        await RunAsync(ProfileResources.Preferences, () => settings.SyncAsync(ct)).ConfigureAwait(false);
        await RunAsync(ProfileResources.Library, () => reconcile ? library.ReconcileAsync(ct) : library.SyncAsync(ct))
            .ConfigureAwait(false);
        await RunAsync(ProfileResources.History, () => history.SyncAsync(reconcile, ct)).ConfigureAwait(false);
        return new(changed, failed);

        async Task RunAsync(ProfileResources resource, Func<Task<bool>> run)
        {
            ct.ThrowIfCancellationRequested();
            if ((requested & resource) == 0) return;
            try
            {
                if (await run().ConfigureAwait(false)) changed |= resource;
            }
            catch (Exception error) when (error is AccountException or LibrarySyncException or HistorySyncException or
                IOException or UnauthorizedAccessException or InvalidDataException)
            {
                ct.ThrowIfCancellationRequested();
                failed |= resource;
                // A snapshot or earlier page may already have committed.
                changed |= resource;
            }
        }
    }
}
