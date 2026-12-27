using Nuvio.Domain.Settings;

namespace Nuvio.Application.Settings;

public interface IProfileSettingsStore
{
    Task<ProfileSettings?> ReadAsync(CancellationToken ct);
    Task WriteAsync(ProfileSettings value, CancellationToken ct);
}

/// <summary>One unlocked profile. Publish a new preference snapshot only after it has been saved.</summary>
public sealed class ProfileSettingsService(IProfileSettingsStore store)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile ProfileSettings current = new();
    public ProfileSettings Current => current;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var loaded = await store.ReadAsync(ct).ConfigureAwait(false) ?? new ProfileSettings();
            ct.ThrowIfCancellationRequested();
            if (!loaded.IsValid()) throw new InvalidDataException("Invalid profile settings.");
            current = loaded;
        }
        finally { gate.Release(); }
    }

    public async Task SaveAsync(ProfileSettings value, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!value.IsValid()) throw new ArgumentOutOfRangeException(nameof(value));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await store.WriteAsync(value, ct).ConfigureAwait(false);
            current = value;
        }
        finally { gate.Release(); }
    }
}
