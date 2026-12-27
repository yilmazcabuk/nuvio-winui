using Nuvio.Domain.Migration;
using Nuvio.Domain.Playback;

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
        var original = Read(copy);
        var exported = codec.Export(copy, original, guest);
        var check = Read(exported);
        if (!guest.SameReturnableSettings(check) || !PreservesTitles(guest, check) ||
            !PreservesProgress(original, guest, check))
            throw new MigrationException("The returned copy could not preserve the requested edits.");
        await files.RestoreAsync(workspace, destination, exported, ct).ConfigureAwait(false);
        return Summary(exported, check);
    }

    private static bool PreservesTitles(GuestProfile guest, GuestProfile check)
    {
        if (guest.Titles.Count != check.Titles.Count) return false;
        var titles = check.Titles.ToDictionary(t => t.ContentId, StringComparer.Ordinal);
        return guest.Titles.All(title => titles.TryGetValue(title.ContentId, out var copy) &&
            title.ContentType == copy.ContentType && title.Name == copy.Name && title.AddedAt == copy.AddedAt &&
            title.Description == copy.Description && title.ReleaseInfo == copy.ReleaseInfo &&
            title.ImdbRating == copy.ImdbRating && title.Genres.SequenceEqual(copy.Genres, StringComparer.Ordinal) &&
            title.PosterShape.Equals(copy.PosterShape, StringComparison.OrdinalIgnoreCase));
    }

    private static bool PreservesProgress(GuestProfile original, GuestProfile guest, GuestProfile check)
    {
        var rows = check.Progress.ToDictionary(p => p.ProgressKey, StringComparer.Ordinal);
        Dictionary<string, PlaybackProgress>? baseline = null;
        foreach (var edit in guest.Progress)
        {
            if (!rows.Remove(edit.ProgressKey, out var row))
            {
                // A standalone mark has no underlying checkpoint. Clearing it leaves only
                // WinUI's local undo information, which must never become an invented seek.
                baseline ??= original.Progress.ToDictionary(p => p.ProgressKey, StringComparer.Ordinal);
                if (!baseline.TryGetValue(edit.ProgressKey, out var prior) || !prior.ManualCompletion ||
                    prior.HistoryOnly || prior.LastPositionMs != 0 || prior.DurationMs != 0 ||
                    prior.ProgressPercent != null || prior.ProgressKey != prior.Session.DefaultProgressKey() ||
                    prior.Watched?.LastWatchedEpochMs != prior.LastUpdatedEpochMs ||
                    prior.MarkWatched(false, 0) != edit) return false;
            }
            else if (edit.ManualCompletion || edit.ClearedWatch != null || row.ManualCompletion)
            {
                if (edit with { ClearedWatch = null } != row) return false;
            }
            else if (edit.Session != row.Session || edit.LastPositionMs != row.LastPositionMs ||
                     edit.DurationMs != row.DurationMs || edit.LastUpdatedEpochMs != row.LastUpdatedEpochMs ||
                     edit.IsCompleted != row.IsCompleted || edit.ProgressPercent != row.ProgressPercent ||
                     edit.HistoryOnly != row.HistoryOnly) return false;
        }
        return rows.Count == 0;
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
