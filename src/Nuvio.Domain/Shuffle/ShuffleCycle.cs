using Nuvio.Domain.Metadata;
using Nuvio.Domain.Streams;

namespace Nuvio.Domain.Shuffle;

public readonly record struct EpisodePosition(int Season, int Number)
{
    public static EpisodePosition From(Episode episode) => new(episode.Season, episode.Number);
}

/// <summary>Carry positions across provider changes. Never reuse a stored stream or stale provider video ID.</summary>
public sealed record ShuffleCycle(EpisodePosition[] Shown, EpisodePosition? Last, Guid Visit)
{
    public static ShuffleCycle Empty { get; } = new([], null, Guid.Empty);

    public (Episode? Pick, ShuffleCycle Next) Select(IEnumerable<EpisodeDetails> episodes, DateTimeOffset now,
        Func<Episode, bool> eligible, Guid visit, Random random)
    {
        var choices = episodes.Where(row => !row.Upcoming(now)).Select(row => row.Video)
            .Where(e => e.Season > 0 && e.Number > 0 && !string.IsNullOrWhiteSpace(e.VideoId))
            .DistinctBy(EpisodePosition.From).DistinctBy(e => e.VideoId).Where(eligible).ToArray();
        if (choices.Length == 0) return (null, this);
        if (visit == Visit && choices.FirstOrDefault(e => EpisodePosition.From(e) == Last) is { } selected)
            return (selected, this);
        var seen = Shown.ToHashSet();
        var remaining = choices.Where(e => !seen.Contains(EpisodePosition.From(e))).ToArray();
        if (remaining.Length == 0)
        {
            seen.ExceptWith(choices.Select(EpisodePosition.From));
            remaining = choices.Where(e => EpisodePosition.From(e) != Last || choices.Length == 1).ToArray();
        }
        var picked = remaining[random.Next(remaining.Length)];
        var position = EpisodePosition.From(picked);
        seen.Add(position);
        return (picked, new(seen.ToArray(), position, visit));
    }
}
