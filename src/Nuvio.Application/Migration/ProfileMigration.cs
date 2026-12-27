using Nuvio.Domain.Migration;

namespace Nuvio.Application.Migration;

public sealed record LegacyCopy(int Slot, IReadOnlyDictionary<string, byte[]> Files);
public sealed record MigrationSummary(int Slot, int Stores, int Titles, int Checkpoints, string Sort);

/// <summary>Only the closed-copy tool needs access to Kotlin's legacy value protection.</summary>
public interface IKotlinValueProtection
{
    byte[] Protect(byte[] plain);
    byte[] Unprotect(byte[] encrypted);
}

public interface ILegacyProfileCodec
{
    GuestProfile Decode(LegacyCopy source);
    LegacyCopy Export(LegacyCopy original, GuestProfile before, GuestProfile current);
}

public interface IMigrationWorkspace
{
    Task<LegacyCopy> ReadCopyAsync(string source, int slot, CancellationToken ct);
    Task<LegacyCopy> ReadBackupAsync(string workspace, CancellationToken ct);
    Task<GuestProfile> ReadGuestAsync(string workspace, int slot, CancellationToken ct);
    Task CreateAsync(string source, string workspace, LegacyCopy backup, GuestProfile guest, CancellationToken ct);
    Task RestoreAsync(string workspace, string destination, LegacyCopy copy, CancellationToken ct);
}

public sealed class ProfileMigration(IMigrationWorkspace files, ILegacyProfileCodec codec)
{
    public async Task<MigrationSummary> InspectAsync(string source, int slot, CancellationToken ct = default)
    {
        var copy = await files.ReadCopyAsync(source, slot, ct).ConfigureAwait(false);
        return Summary(copy, Read(copy));
    }

    public async Task<MigrationSummary> ImportAsync(
        string source, int slot, string workspace, CancellationToken ct = default)
    {
        var copy = await files.ReadCopyAsync(source, slot, ct).ConfigureAwait(false);
        var guest = Read(copy);
        await files.CreateAsync(source, workspace, copy, guest, ct).ConfigureAwait(false);
        return Summary(copy, guest);
    }

    /// <summary>Use the protected copy's slot, never a caller-supplied live account identity.</summary>
    public async Task<MigrationSummary> InspectWorkspaceAsync(string workspace, CancellationToken ct = default)
    {
        var copy = await files.ReadBackupAsync(workspace, ct).ConfigureAwait(false);
        var guest = await files.ReadGuestAsync(workspace, copy.Slot, ct).ConfigureAwait(false);
        guest.Validate();
        if (guest.Slot != copy.Slot) throw new MigrationException("The guest copy belongs to a different profile.");
        return Summary(copy, guest);
    }

    public async Task<MigrationSummary> ExportAsync(string workspace, string destination, CancellationToken ct = default)
    {
        var copy = await files.ReadBackupAsync(workspace, ct).ConfigureAwait(false);
        var guest = await files.ReadGuestAsync(workspace, copy.Slot, ct).ConfigureAwait(false);
        guest.Validate();
        var exported = codec.Export(copy, Read(copy), guest);
        var check = Read(exported);
        var rows = check.Progress.ToDictionary(p => p.ProgressKey, StringComparer.Ordinal);
        if (guest.Settings.Sort != check.Settings.Sort || guest.Progress.Count != rows.Count ||
            guest.Progress.Any(p => !rows.TryGetValue(p.ProgressKey, out var copyRow) ||
                p.Session != copyRow.Session || p.LastPositionMs != copyRow.LastPositionMs ||
                p.DurationMs != copyRow.DurationMs || p.LastUpdatedEpochMs != copyRow.LastUpdatedEpochMs ||
                p.IsCompleted != copyRow.IsCompleted || p.ProgressPercent != copyRow.ProgressPercent))
            throw new MigrationException("The returned copy could not preserve the requested edits.");
        await files.RestoreAsync(workspace, destination, exported, ct).ConfigureAwait(false);
        return Summary(exported, check);
    }

    // Recovery works even after an interrupted or invalid edit in the guest profile.
    public async Task RollbackAsync(string workspace, string destination, CancellationToken ct = default)
    {
        var copy = await files.ReadBackupAsync(workspace, ct).ConfigureAwait(false);
        await files.RestoreAsync(workspace, destination, copy, ct).ConfigureAwait(false);
    }

    private GuestProfile Read(LegacyCopy source)
    {
        var guest = codec.Decode(source);
        guest.Validate();
        return guest;
    }

    private static MigrationSummary Summary(LegacyCopy copy, GuestProfile profile) =>
        new(profile.Slot, copy.Files.Count, profile.Titles.Count, profile.Progress.Count, profile.SortToken());
}
