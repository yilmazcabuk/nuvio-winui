namespace Nuvio.Domain.Streams;

public sealed record StreamOption(string Name, string Description, string Url)
{
    // Optional provider hints used to match subtitles to this particular release.
    public string? Filename { get; init; }
    public string? VideoHash { get; init; }
    public long? VideoSize { get; init; }

    // A playback URL can contain access credentials.
    public override string ToString() => Name;
}

public sealed record Episode(string VideoId, int Season, int Number, string Title)
{
    public DateTimeOffset? Released { get; init; }
    public string? Thumbnail { get; init; }

    public override string ToString() => Title;

    // Providers can reassign a video ID. Only resume an unambiguous episode of the same series.
    public Episode? ResolveForResume(IEnumerable<Episode> current)
    {
        Episode? match = null;
        foreach (var episode in current)
        {
            if (episode.Season != Season || episode.Number != Number) continue;
            if (match != null) return null;
            match = episode;
        }
        return match;
    }
}

public sealed record AddonCatalog(string Type, string Id, bool RequiresExtras)
{
    public string? Name { get; init; }
    public bool SupportsSearch { get; init; }
    public bool SupportsSkip { get; init; }
}
