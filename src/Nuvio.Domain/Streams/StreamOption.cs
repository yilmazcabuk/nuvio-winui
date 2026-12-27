namespace Nuvio.Domain.Streams;

public sealed record StreamOption(string Name, string Description, string Url)
{
    // A playback URL can contain access credentials.
    public override string ToString() => Name;
}

public sealed record Episode(string VideoId, int Season, int Number, string Title);

public sealed record AddonCatalog(string Type, string Id, bool RequiresExtras);
