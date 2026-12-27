using Nuvio.Domain.Playback;
using Nuvio.Domain.Settings;

namespace Nuvio.Application.Settings;

// Adapters can retain the remote document behind this snapshot without persisting it locally.
public class RemoteProfileSettings(ProfileSettings? value)
{
    public ProfileSettings? Value { get; } = value;
    public IReadOnlyList<NextUpKey> HiddenNextUp { get; init; } = [];
}

public sealed record ProfileSettingsUpdate(ProfileSettings Preferences, IReadOnlyList<NextUpKey> HiddenNextUp);

public interface IProfileSettingsRemote
{
    Task<RemoteProfileSettings> ReadSettingsAsync(int slot, CancellationToken ct);
    Task PushSettingsAsync(int slot, RemoteProfileSettings basis, ProfileSettingsUpdate update, CancellationToken ct);
}

public sealed partial class ProfileSettingsService
{
    private readonly SemaphoreSlim syncGate = new(1, 1);

    public async Task<bool> SyncAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (remote == null) return false;
        await syncGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!loaded) await RestoreAsync(ct).ConfigureAwait(false);
            var basis = await remote.ReadSettingsAsync(slot, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (basis.Value is { } value && !value.IsValid() || !NextUpVisibility.Valid(basis.HiddenNextUp))
                throw new InvalidDataException("Invalid remote settings.");

            // Avoid holding the local write lock while waiting for another device.
            var sent = state;
            var merged = sent.Merge(basis.Value);
            var hidden = sent.NextUp.Merge(basis.HiddenNextUp);
            if (!NextUpVisibility.Valid(hidden)) throw new InvalidDataException("Invalid hidden episodes.");
            if (sent.Pending != PreferenceFields.None && merged != basis.Value || !hidden.SequenceEqual(basis.HiddenNextUp))
                await remote.PushSettingsAsync(slot, basis, new(merged, hidden), ct).ConfigureAwait(false);

            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var updated = state.Acknowledge(sent, merged) with
                {
                    NextUp = state.NextUp.Acknowledge(sent.NextUp, hidden)
                };
                if (updated == state) return false;
                if (!updated.IsValid()) throw new InvalidDataException("Invalid merged settings.");
                var changed = updated.Value != state.Value || !updated.NextUp.Hidden.SequenceEqual(state.NextUp.Hidden);
                await store.WriteAsync(updated, ct).ConfigureAwait(false);
                state = updated;
                return changed;
            }
            finally { gate.Release(); }
        }
        finally { syncGate.Release(); }
    }
}
