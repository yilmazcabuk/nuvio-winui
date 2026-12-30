using Nuvio.Domain.Playback;

namespace Nuvio.Domain.Party;

public sealed record PartyMedia(string Type, string MetaId, string MetaType, string Title = "",
    int? Season = null, int? Episode = null)
{
    public string Key => FormattableString.Invariant($"{MetaType.ToLowerInvariant()}|{MetaId}|{Season}|{Episode}");

    // Only catalog identifiers can be passed on to this guest's metadata and stream providers.
    public bool HasCatalogIdentity() =>
        MetaId is { Length: > 0 and <= 160 } and not ("." or "..") &&
        MetaId.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or ':' or '.') &&
        Type == MetaType && (Type, Season, Episode) is ("movie", null, null) or ("series", >= 0, > 0);

    // Providers can skip episodes and use different video IDs. Only catalog coordinates identify an advance.
    public bool IsLaterEpisodeOf(PartyMedia current) =>
        Type == "series" && current.Type == "series" && MetaId == current.MetaId &&
        HasCatalogIdentity() && current.HasCatalogIdentity() &&
        (Season > current.Season || Season == current.Season && Episode > current.Episode);

    public static PartyMedia? From(PlaybackSession session)
    {
        // A catalog identifier is sufficient to match two independent sources. Never send video URLs or headers.
        if (!session.IsCatalog || session.ParentMetaId is not { } id) return null;
        var type = session.SeasonNumber.HasValue ? "series" : "movie";
        var media = new PartyMedia(type, id, type, session.Title, session.SeasonNumber, session.EpisodeNumber);
        return media.HasCatalogIdentity() ? media : null;
    }
}

public sealed record PartyMember(Guid Id, string DisplayName, string? AvatarUrl = null, string? AvatarColor = null);
public sealed record PartyMessage(long Id, Guid MemberId, string Name, string Body, long SentAt, bool Mine);
public sealed record PartyPreview(PartyMedia? Media, PartyMember? Host, int Members, int MaxMembers, string? Error = null,
    PartyMember[]? Participants = null)
{
    public string Code { get; init; } = "";
    public override string ToString() => $"Party preview ({Members}/{MaxMembers})";
}
public sealed record PartyRoom(Guid Id, string Code, Guid? HostMemberId, bool HostOnly, PartyMedia Media,
    PartyPlayback? Playback, int MaxMembers);
public sealed record PartySnapshot(PartyRoom? Party, PartyMember[] Members, Guid? MemberId, long ServerTimeMs,
    string? Error = null, bool? Ok = null)
{
    public bool IsHost => MemberId.HasValue && MemberId == Party?.HostMemberId;
    public bool CanControl => Party != null && MemberId.HasValue &&
        (IsHost || !Party.HostOnly && Party.Playback?.Waiting != true);

    public static string? ParseCode(string input)
    {
        var code = input.Trim().Replace(" ", "").Replace("-", "").ToUpperInvariant();
        return code.Length == 6 && code.All(char.IsAsciiLetterOrDigit) ? code : null;
    }
}
