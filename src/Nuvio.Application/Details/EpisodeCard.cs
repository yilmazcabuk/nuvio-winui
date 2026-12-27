using Nuvio.Application.Library;
using Nuvio.Domain.Metadata;
using Nuvio.Domain.Settings;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Details;

public sealed record EpisodeCard(Episode Video, bool Watched, bool Upcoming, bool Obscured,
    string? Synopsis, float? Rating, double Progress)
{
    public static EpisodeCard Create(LibraryEntry entry, EpisodeDetails details, ProfileSettings preferences,
        DateTimeOffset now, bool reveal = false)
    {
        var episode = details.Video;
        var watched = DetailService.Watched(entry, episode);
        var hidden = preferences.BlurNextUp && !watched && !reveal;
        var progress = entry.ProgressFor(episode);
        var percent = progress is { DurationMs: > 0 }
            ? Math.Clamp(100d * progress.LastPositionMs / progress.DurationMs, 0, 100) : 0;
        return new(episode, watched, details.Upcoming(now), hidden, hidden ? null : details.Overview,
            hidden ? null : details.Rating, watched ? 100 : percent);
    }
}
