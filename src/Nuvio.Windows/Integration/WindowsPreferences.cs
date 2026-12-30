using System.Security.Cryptography;
using System.Text;

namespace Nuvio.Windows.Integration;

public enum WindowIcon { Original, ArcticBlue, Copper, Emerald, Gold, Graphite, RoseGold }

public sealed record WindowsPreferences(bool CloseToTray = false, WindowIcon Icon = WindowIcon.Original,
    string? DiscordApplicationId = null, bool ReduceMotion = false)
{
    public static bool IsApplicationId(string? value) => value is { Length: >= 16 and <= 20 } &&
        value[0] != '0' && value.All(char.IsAsciiDigit) && ulong.TryParse(value, out _);

    public Stream OpenIcon(string installation) => File.OpenRead(IconPath(installation));

    public string IconPath(string installation)
    {
        string? file = Icon switch
        {
            WindowIcon.ArcticBlue => "arctic_blue.ico",
            WindowIcon.Copper => "copper.ico",
            WindowIcon.Emerald => "emerald.ico",
            WindowIcon.Gold => "gold.ico",
            WindowIcon.Graphite => "graphite.ico",
            WindowIcon.RoseGold => "rose_gold.ico",
            _ => null
        };
        return file == null ? Path.Combine(installation, "Assets", "Nuvio.ico")
            : Path.Combine(installation, "Assets", "Windows", file);
    }
}

/// <summary>Device preferences stay outside synced settings and imported workspaces.
/// Activity sharing requires separate consent for each unlocked account profile.</summary>
public sealed class WindowsPreferencesStore(string root)
{
    private readonly string path = Path.Combine(root, "windows.json");
    private sealed record Choices(bool CloseToTray, WindowIcon Icon, Dictionary<string, string> Sharing, bool ReduceMotion = false);

    private Choices Read() => LocalState.Load<Choices>(path) is { Sharing: not null } current &&
        Enum.IsDefined(current.Icon) ? current : new(false, WindowIcon.Original, []);

    private static string Key(string directory) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(directory))));

    public WindowsPreferences Load(string? profileDirectory = null)
    {
        var options = Read();
        var id = profileDirectory == null ? null : options.Sharing.GetValueOrDefault(Key(profileDirectory));
        return new(options.CloseToTray, options.Icon, WindowsPreferences.IsApplicationId(id) ? id : null, options.ReduceMotion);
    }

    public void Save(string profileDirectory, WindowsPreferences value)
    {
        if (!Enum.IsDefined(value.Icon)) throw new ArgumentOutOfRangeException(nameof(value));
        var sharing = Read().Sharing;
        string profile = Key(profileDirectory);
        if (value.DiscordApplicationId == null) sharing.Remove(profile);
        else if (WindowsPreferences.IsApplicationId(value.DiscordApplicationId)) sharing[profile] = value.DiscordApplicationId;
        else throw new ArgumentException("Enter a numeric application ID.", nameof(value));
        LocalState.Save(path, new Choices(value.CloseToTray, value.Icon, sharing, value.ReduceMotion));
    }
}
