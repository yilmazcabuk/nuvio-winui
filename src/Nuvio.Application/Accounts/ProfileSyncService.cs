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
    Addons = 8,
    Plugins = 16,
    All = Preferences | Addons | Plugins | Library | History
}

public sealed record ProfileSyncResult(ProfileResources Changed, ProfileResources Failed)
{
    public bool ProfileRetired { get; init; }
}

/// <summary>Preferences precede content. Independent collections can recover even if one endpoint is offline.</summary>
public sealed class ProfileSyncService(ProfileSettingsService settings, SavedLibraryService library, HistorySyncService history,
    ProfileProviders? providers = null) : IProfileSync
{
    public ProfileProviders? Providers { get; } = providers;

    public Task<ProfileSyncResult> SyncAsync(ProfileResources requested, bool reconcile, CancellationToken ct) =>
        SyncAsync(requested, reconcile ? requested : ProfileResources.None, ct);

    public async Task<ProfileSyncResult> SyncAsync(ProfileResources requested, ProfileResources reconcile, CancellationToken ct)
    {
        var changed = ProfileResources.None;
        var failed = ProfileResources.None;
        bool retired = false;
        await RunAsync(ProfileResources.Preferences, () => settings.SyncAsync(ct)).ConfigureAwait(false);
        if (Providers != null)
        {
            await RunAsync(ProfileResources.Addons, () => Providers.SyncAsync(ProviderList.Addons, ct)).ConfigureAwait(false);
            await RunAsync(ProfileResources.Plugins, () => Providers.SyncAsync(ProviderList.Plugins, ct)).ConfigureAwait(false);
        }
        await RunAsync(ProfileResources.Library, () => reconcile.HasFlag(ProfileResources.Library)
            ? library.ReconcileAsync(ct) : library.SyncAsync(ct))
            .ConfigureAwait(false);
        await RunAsync(ProfileResources.History, () => history.SyncAsync(reconcile.HasFlag(ProfileResources.History), ct))
            .ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return new(changed, failed) { ProfileRetired = retired };

        async Task RunAsync(ProfileResources resource, Func<Task<bool>> run)
        {
            ct.ThrowIfCancellationRequested();
            if (retired || (requested & resource) == 0) return;
            try
            {
                if (await run().ConfigureAwait(false)) changed |= resource;
            }
            catch (Exception error) when (error is AccountException or LibrarySyncException or HistorySyncException or
                IOException or UnauthorizedAccessException or InvalidDataException or TimeoutException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                retired = error is AccountException { ProfileRetired: true };
                failed |= resource;
                // A snapshot or earlier page may already have committed.
                changed |= resource;
            }
        }
    }
}
