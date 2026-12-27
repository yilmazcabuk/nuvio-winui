namespace Nuvio.Domain.Accounts;

public sealed record AccountProfile(
    string Id,
    int ProfileIndex,
    string Name,
    bool PinEnabled,
    string? AvatarUrl = null,
    string AvatarColorHex = "#1E88E5")
{
    public bool HasValidSlot => ProfileIndex is >= 1 and <= 6;

    public static bool IsPin(string? value) =>
        value is { Length: 4 } && value.All(char.IsAsciiDigit);
}

public sealed record LibraryTitle(string ContentId, string ContentType, string Name)
{
    public string? Poster { get; init; }
    public string PosterShape { get; init; } = "POSTER";
    public string? Background { get; init; }
    public string? Description { get; init; }
    public string? ReleaseInfo { get; init; }
    public float? ImdbRating { get; init; }
    public string[] Genres { get; init; } = [];
    public string? AddonBaseUrl { get; init; }
    public long AddedAt { get; init; }
    public string? Status { get; init; }
    public long StatusUpdatedAt { get; init; }
}
