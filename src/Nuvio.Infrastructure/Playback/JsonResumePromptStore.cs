using Nuvio.Application.Playback;
using Nuvio.Infrastructure.Storage;

namespace Nuvio.Infrastructure.Playback;

public sealed class JsonResumePromptStore(string directory) : IResumePromptStore
{
    private readonly JsonProfileFile<ResumeTarget> file = new(directory, "resume", Validate);

    private static void Validate(IReadOnlyList<ResumeTarget> entries, int profileId)
    {
        if (entries.Count == 0) return;
        if (entries is not [var target] || target == null || target.ProfileId != profileId ||
            string.IsNullOrWhiteSpace(target.Identity.ContentId) ||
            target.Identity.Season.HasValue != target.Identity.Episode.HasValue ||
            target.Identity.Season is < 0 || target.Identity.Episode is < 0 ||
            !target.IsCatalog && target.Identity.Season.HasValue)
            throw new InvalidDataException("Invalid resume target.");
    }

    public Task SaveAsync(ResumeTarget target, CancellationToken ct) =>
        file.EditAsync(target.ProfileId, items =>
        {
            items.Clear();
            items.Add(target);
            return true;
        }, ct);

    public Task ClearAsync(ResumeTarget target, CancellationToken ct) =>
        file.EditAsync(target.ProfileId, items => items.Remove(target), ct);

    public async Task<ResumeTarget?> TakeAsync(int profileId, CancellationToken ct)
    {
        // The usual launch has no marker. Avoid creating a directory or lease on that path.
        if ((await file.ReadAsync(profileId, ct).ConfigureAwait(false)).Count == 0) return null;
        return await file.EditAsync(profileId, items =>
        {
            var current = items.SingleOrDefault();
            items.Clear();
            return current;
        }, ct).ConfigureAwait(false);
    }
}
