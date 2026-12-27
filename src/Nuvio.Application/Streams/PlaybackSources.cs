using Nuvio.Domain.Accounts;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Streams;

namespace Nuvio.Application.Streams;

/// <summary>Keep the menu's episode identities fixed from discovery through selection.</summary>
public sealed class PlaybackSources(StreamSources sources, LibraryTitle title, int? tmdb, Episode? current,
    IReadOnlyList<Episode> episodes, DateTimeOffset now)
{
    public Episode? Current { get; } = current;
    public Episode? Next { get; } = current is { Season: > 0 }
        ? new NextUp(new(title.ContentId, current.Season, current.Number), 0).Resolve(episodes, now)
        : null;

    public Task<IReadOnlyList<StreamOption>> LoadAsync(bool next, CancellationToken ct, bool refresh = false)
    {
        ct.ThrowIfCancellationRequested();
        if (next && Next == null) return Task.FromResult<IReadOnlyList<StreamOption>>([]);
        return sources.FindAsync(title, tmdb, next ? Next : Current, ct, refresh);
    }

    public PlaybackSources Advance(DateTimeOffset at) => Next == null
        ? throw new InvalidOperationException("No next episode is available.")
        : new(sources, title, tmdb, Next, episodes, at);
}
