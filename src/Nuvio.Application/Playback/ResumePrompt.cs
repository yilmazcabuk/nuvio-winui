using Nuvio.Application.Library;
using Nuvio.Domain.Playback;

namespace Nuvio.Application.Playback;

// Never persist the stream URL or a provider's playback token. Rejoin the local library on launch.
public sealed record ResumeTarget(int ProfileId, bool IsCatalog, HistoryIdentity Identity)
{
    public static ResumeTarget From(PlaybackSession session) =>
        new(session.ProfileId, session.IsCatalog, HistoryIdentity.Of(session));

    public bool Matches(LibraryEntry entry)
    {
        if (entry.Progress is not { HistoryOnly: false } progress ||
            progress.Session.ProfileId != ProfileId || progress.Session.IsCatalog != IsCatalog ||
            HistoryIdentity.Of(progress.Session) != Identity) return false;
        if (entry.CanResume) return true;

        // A completed episode may continue into a released successor already resolved by Home.
        return progress.IsCompleted && !entry.IsUpcoming && !entry.NextUpHidden && entry.NextEpisode != null &&
            entry.Completion?.Key is { } key && key.ContentId == Identity.ContentId &&
            key.Season == Identity.Season && key.Number == Identity.Episode;
    }
}

public interface IResumePromptStore
{
    Task SaveAsync(ResumeTarget target, CancellationToken ct);
    Task ClearAsync(ResumeTarget target, CancellationToken ct);
    Task<ResumeTarget?> TakeAsync(int profileId, CancellationToken ct);
}

/// <summary>One optional local handoff. A broken hint must never block playback or loading a profile.</summary>
public sealed class ResumePrompt(IResumePromptStore store, int profileId)
{
    public async Task<ResumeTarget?> ConsumeAsync(bool enabled, CancellationToken ct = default)
    {
        try
        {
            var target = await store.TakeAsync(profileId, ct).ConfigureAwait(false);
            return enabled && target?.ProfileId == profileId ? target : null;
        }
        catch (Exception e) when (StorageFailure(e)) { return null; }
    }

    internal async Task RememberAsync(PlaybackSession session, bool active)
    {
        if (session.ProfileId != profileId) return;
        var target = ResumeTarget.From(session);
        try
        {
            if (active) await store.SaveAsync(target, CancellationToken.None).ConfigureAwait(false);
            else await store.ClearAsync(target, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (StorageFailure(e)) { }
    }

    private static bool StorageFailure(Exception e) =>
        e is IOException or InvalidDataException or UnauthorizedAccessException;
}
