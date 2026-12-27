namespace Nuvio.Domain.Accounts;

public sealed partial record AccountProfile
{
    public string? AvatarId { get; init; }
    public bool UsesPrimaryAddons { get; init; }
    public bool UsesPrimaryPlugins { get; init; }
    public bool CanDelete() => HasValidSlot && ProfileIndex != 1;

    public static int? AvailableSlot(IReadOnlyList<AccountProfile> profiles)
    {
        for (var slot = 1; slot <= 6; slot++)
            if (profiles.All(profile => profile.ProfileIndex != slot)) return slot;
        return null;
    }
}

public sealed record ProfileAvatar(string Id, string Name, string Url);

/// <summary>Omitting an avatar selection preserves any custom image already on the server.</summary>
public sealed record ProfileIdentity(string Name, string ColorHex, ProfileAvatar? Avatar = null, bool UseInitials = false)
{
    public bool HasValidName => !string.IsNullOrWhiteSpace(Name) && !Name.Any(char.IsControl) &&
        Name.Trim().EnumerateRunes().Count() <= 64;

    public bool HasValidColor => ColorHex is { Length: 7 } && ColorHex[0] == '#' && ColorHex.Skip(1).All(char.IsAsciiHexDigit);
}
