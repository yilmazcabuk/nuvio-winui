namespace Nuvio.Domain.Playback;

/// <summary>Stream indices are local to a source. A later episode may reuse the same index
/// for a different language, commentary track or forced-only captions.</summary>
public sealed record TrackPreference(int Id, string? Label, string? Language, bool External, bool Forced)
{
    public static TrackPreference From(int id, string? label, string? language, bool external, bool forced)
    {
        var name = label?.Trim();
        if (name is not { Length: > 0 and <= 256 } || name.Contains('/') || name.Contains('\\') ||
            name.Any(char.IsControl)) name = null;
        return new(id, name, ContentLanguage.Normalize(language), external, forced);
    }

    public int? Match(IEnumerable<TrackPreference> available)
    {
        int? best = null;
        int score = 0;
        foreach (var item in available)
        {
            if (item.External != External || item.Forced != Forced) continue;
            if (Language != null && item.Language != Language) continue;
            bool same = Label != null && Label.Equals(item.Label, StringComparison.OrdinalIgnoreCase);
            // Sidecar IDs are assigned in directory enumeration order. Only restore a named
            // sidecar already discovered in this source. Never open a saved path or URL.
            if (External && !same) continue;
            bool contains = Label != null && item.Label?.Contains(Label, StringComparison.OrdinalIgnoreCase) == true;
            int rank = same ? (item.Id == Id ? 5 : 4) : contains ? (item.Id == Id ? 3 : 2) : Language != null ? 1 : 0;
            if (rank <= score) continue;
            score = rank;
            best = item.Id;
        }
        return best;
    }
}

/// <summary>An absent preference keeps automatic selection. An explicit empty choice turns subtitles off.</summary>
public sealed record SubtitlePreference(TrackPreference? Track);
public sealed record PlayerTrackPreferences(TrackPreference? Audio = null, SubtitlePreference? Primary = null,
    SubtitlePreference? Secondary = null);
