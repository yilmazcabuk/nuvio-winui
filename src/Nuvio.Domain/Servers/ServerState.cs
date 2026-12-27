namespace Nuvio.Domain.Servers;

public enum ServerKind { Jellyfin, Emby, Plex, Silo }
public enum ServerItemKind { Library, Series, Season, Movie, Episode }
public enum ServerEvent { Start, Progress, Pause, Resume, Stop }

public sealed record ServerState(ServerConnection[] Connections, int Version = 1);

public sealed record ServerIdentity(Guid Id, ServerKind Kind, string Address, string Name, string Account)
{
    public override string ToString() => $"{Name}  ·  {Kind}";
}

// The profile snapshot is the only durable owner of credentials. No password or PIN belongs here.
public sealed record ServerConnection(ServerIdentity Identity, string DeviceId, string UserId, string Access)
{
    public string? Refresh { get; init; }
    public string? ProfileToken { get; init; }
    public string? ServerId { get; init; }
    public DateTimeOffset? Expires { get; init; }
    public DateTimeOffset? RenewAt { get; init; }
    public override string ToString() => Identity.ToString();
}

public sealed record ServerItem(string Id, string Name, ServerItemKind Kind, int? Season = null, int? Number = null)
{
    public bool Playable => Kind is ServerItemKind.Movie or ServerItemKind.Episode;
    public bool Played { get; init; }
    public string? Category { get; init; }
    public string? ParentId { get; init; }
    public string? Year { get; init; }
    public override string ToString() => Name;
}

public sealed record ServerPage(ServerItem[] Items, string? Next = null);
public sealed record ServerReport(ServerEvent Event, long PositionMs, long DurationMs, bool Paused, long Sequence);
