using Nuvio.Domain.Accounts;

namespace Nuvio.Domain.Tracking;

public enum Tracker { Trakt, Simkl, MdbList }
public enum TrackingAction { Add, Remove, Watch, Unwatch, Start, Pause, Stop }

public sealed record TrackingTitle(string Id, string Name, bool Series, int? Season = null, int? Episode = null)
{
    public bool HasEpisode => Season.HasValue && Episode.HasValue;
    public string Label => HasEpisode ? $"{Name} · S{Season} E{Episode}" : Name;
    public bool SameTitle(TrackingTitle other) => Series == other.Series && Id == other.Id;
    public bool Matches(TrackingTitle other) => SameTitle(other) && Season == other.Season && Episode == other.Episode;
    public LibraryTitle CatalogTitle() => new(Id, Series ? "series" : "movie", Name);

    // Never transmit provider URLs, opaque playback keys, local paths or free text as media IDs.
    public static string? ExternalId(string? input)
    {
        if (string.IsNullOrEmpty(input) || input.Length > 48) return null;
        var id = input.StartsWith("imdb:", StringComparison.Ordinal) ? input[5..] : input;
        if (id.StartsWith("tt", StringComparison.Ordinal) && id.Length is >= 3 and <= 20 && id[2..].All(char.IsAsciiDigit)) return id;
        var parts = id.Split(':');
        return parts is ["tmdb" or "tvdb" or "simkl" or "trakt" or "mdblist", var number] &&
            number.All(char.IsAsciiDigit) && long.TryParse(number, out var value) && value > 0 ? id : null;
    }

    public bool ValidFor(Tracker tracker) =>
        Id == ExternalId(Id) && Name is { Length: > 0 and <= 512 } &&
        (Season == null && Episode == null || Series && Season >= 0 && Episode > 0) &&
        (!Id.StartsWith("simkl:", StringComparison.Ordinal) || tracker == Tracker.Simkl) &&
        (!Id.StartsWith("mdblist:", StringComparison.Ordinal) || tracker == Tracker.MdbList);
}

public sealed record TrackingList(string Id, string Name, bool Writable, TrackingTitle[] Titles);
public sealed record TrackingPosition(TrackingTitle Title, double Percent, long UpdatedAt);
public sealed record TrackingSnapshot(TrackingList[] Lists, TrackingPosition[] Playback, TrackingTitle[] Watched,
    string? Activity = null, TrackingTitle[]? Hidden = null)
{
    public static TrackingSnapshot Empty { get; } = new([], [], []);
}

public sealed record TrackingEdit(Guid Revision, TrackingAction Action, TrackingTitle Title, string ListId,
    double Percent, long CreatedAt)
{
    public bool IsList => Action is TrackingAction.Add or TrackingAction.Remove;
    public bool IsReport => Action is TrackingAction.Start or TrackingAction.Pause or TrackingAction.Stop;
    // Simkl statuses are mutually exclusive. A title may belong to several independent Trakt or MDBList lists.
    public bool Replaces(TrackingEdit previous, Tracker provider) => IsList == previous.IsList &&
        IsReport == previous.IsReport && (ListId == previous.ListId || IsList && provider == Tracker.Simkl) &&
        Title.Matches(previous.Title);
}

public sealed record TrackingAccount(Tracker Provider, string ClientId, string Secret, string Access,
    string Refresh, long ExpiresAt, string Subject, string Name)
{
    public override string ToString() => Provider.ToString();
}

public sealed record TrackerState(Guid Connection, TrackingAccount Account, bool ReportPlayback, TrackingSnapshot Snapshot,
    TrackingEdit[] Pending, string[] HiddenLists, TrackingPosition[] Optimistic)
{
    public Tracker Provider => Account.Provider;
}

public sealed record TrackingData(Tracker? Source, TrackerState[] Accounts)
{
    public static TrackingData Empty { get; } = new(null, []);
    public TrackerState? Find(Tracker provider) => Accounts.FirstOrDefault(a => a.Provider == provider);
    public TrackingData With(TrackerState account) => this with
    {
        Accounts = [.. Accounts.Where(a => a.Provider != account.Provider), account]
    };
}
