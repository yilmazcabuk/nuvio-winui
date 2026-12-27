using Nuvio.Domain.Playback;

namespace Nuvio.Domain.Party;

public sealed record PartyMedia(string Type, string MetaId, string MetaType, string Title = "",
    int? Season = null, int? Episode = null)
{
    public string Key => FormattableString.Invariant($"{MetaType.ToLowerInvariant()}|{MetaId}|{Season}|{Episode}");

    public static PartyMedia? From(PlaybackSession session)
    {
        // A catalog identifier is sufficient to match two independent sources. Never send video URLs or headers.
        if (!session.IsCatalog || session.ParentMetaId is not { Length: > 0 and <= 160 } id ||
            !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or ':' or '.') ||
            session.SeasonNumber.HasValue != session.EpisodeNumber.HasValue ||
            session.SeasonNumber < 0 || session.EpisodeNumber <= 0) return null;
        var type = session.SeasonNumber.HasValue ? "series" : "movie";
        return new(type, id, type, session.Title, session.SeasonNumber, session.EpisodeNumber);
    }
}

public sealed record PartyMember(Guid Id, string DisplayName);
public sealed record PartyMessage(long Id, Guid MemberId, string Name, string Body, long SentAt, bool Mine);
public sealed record PartyPreview(PartyMedia? Media, PartyMember? Host, int Members, int MaxMembers, string? Error = null);
public sealed record PartyRoom(Guid Id, string Code, Guid? HostMemberId, bool HostOnly, PartyMedia Media,
    PartyPlayback? Playback, int MaxMembers);
public sealed record PartySnapshot(PartyRoom? Party, PartyMember[] Members, Guid? MemberId, long ServerTimeMs,
    string? Error = null, bool? Ok = null)
{
    public bool IsHost => MemberId.HasValue && MemberId == Party?.HostMemberId;
    public bool CanControl => Party != null && MemberId.HasValue && (IsHost || !Party.HostOnly);

    public static string? ParseCode(string input)
    {
        var code = input.Trim().Replace(" ", "").Replace("-", "").ToUpperInvariant();
        return code.Length == 6 && code.All(char.IsAsciiLetterOrDigit) ? code : null;
    }
}
