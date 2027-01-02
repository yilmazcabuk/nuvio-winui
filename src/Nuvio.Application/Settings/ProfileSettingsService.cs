using Nuvio.Domain.Settings;
using Nuvio.Domain.Playback;
using Nuvio.Application.Playback;

namespace Nuvio.Application.Settings;

public interface IProfileSettingsStore
{
    Task<ProfileSettingsState?> ReadAsync(CancellationToken ct);
    Task WriteAsync(ProfileSettingsState value, CancellationToken ct);
    Task<ProfileSettings> ReadImportAsync(string path, ProfileSettings defaults, CancellationToken ct);
    Task ExportAsync(string path, ProfileSettings value, CancellationToken ct);
}

/// <summary>One unlocked profile. Publish a new preference snapshot only after it has been saved.</summary>
public sealed partial class ProfileSettingsService(IProfileSettingsStore store, IProfileSettingsRemote? remote = null, int slot = 1)
    : INextUpRestorer
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile ProfileSettingsState state = new(new());
    private bool loaded;
    public ProfileSettings Current => state.Value;
    public bool HasPendingChanges => state.Pending != PreferenceFields.None || state.NextUp.Pending.Count > 0;
    public IReadOnlyList<NextUpKey> HiddenNextUp => state.NextUp.Hidden;

    public Task SetNextUpHiddenAsync(NextUpKey key, bool hidden, CancellationToken ct = default) =>
        UpdateNextUpAsync(value => value.Edit(key, hidden, remote != null), ct);

    public Task RestoreNextUpAsync(IReadOnlyList<string> seriesIds, CancellationToken ct = default) =>
        UpdateNextUpAsync(value => value.RestoreSeries(seriesIds, remote != null), ct);

    private async Task UpdateNextUpAsync(Func<NextUpVisibility, NextUpVisibility> edit, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var updated = state with { NextUp = edit(state.NextUp) };
            if (updated == state) return;
            if (!updated.IsValid()) throw new InvalidDataException("Too many hidden episodes.");
            await store.WriteAsync(updated, ct).ConfigureAwait(false);
            state = updated;
        }
        finally { gate.Release(); }
    }

    // Navigation state stays local. It never touches the pending profile sync mask.
    public string LastTab => state.LastTab;

    public async Task SetLastTabAsync(string tab, CancellationToken ct = default)
    {
        if (tab is not ("Home" or "Discover" or "Library")) throw new ArgumentOutOfRangeException(nameof(tab));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (state.LastTab == tab) return;
            var updated = state with { LastTab = tab };
            await store.WriteAsync(updated, ct).ConfigureAwait(false);
            state = updated;
        }
        finally { gate.Release(); }
    }

    // An import is a draft. Only an explicit SaveAsync can publish it to the active profile.
    public async Task<ProfileSettings> PreviewImportAsync(string path, ProfileSettings draft, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var candidate = await store.ReadImportAsync(path, draft, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (!candidate.IsValid()) throw new InvalidDataException("Invalid profile settings.");
        return candidate;
    }

    public Task ExportAsync(string path, ProfileSettings value, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!value.IsValid()) throw new ArgumentOutOfRangeException(nameof(value));
        return store.ExportAsync(path, value, ct);
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        await syncGate.WaitAsync(ct).ConfigureAwait(false);
        try { await RestoreAsync(ct).ConfigureAwait(false); }
        finally { syncGate.Release(); }
    }

    private async Task RestoreAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var saved = await store.ReadAsync(ct).ConfigureAwait(false) ?? new ProfileSettingsState(new());
            ct.ThrowIfCancellationRequested();
            if (!saved.IsValid()) throw new InvalidDataException("Invalid profile settings.");
            state = remote == null ? saved with
            {
                Pending = PreferenceFields.None,
                NextUp = saved.NextUp with { Pending = [] }
            } : saved;
            loaded = true;
        }
        finally { gate.Release(); }
    }

    public Task SaveAsync(ProfileSettings value, CancellationToken ct = default) =>
        SaveDraftAsync(null, value, ct);

    public async Task SaveDraftAsync(ProfileSettings? original, ProfileSettings value, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!value.IsValid()) throw new ArgumentOutOfRangeException(nameof(value));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var updated = state.Edit(original ?? Current, value, remote != null);
            await store.WriteAsync(updated, ct).ConfigureAwait(false);
            state = updated;
            loaded = true;
        }
        finally { gate.Release(); }
    }
}
