namespace Nuvio.Domain.Settings;

public enum TrailerPreview { OnHover, Off, Automatic }
public enum NavigationStyle { Automatic, Icons, Text, IconsAndText }
public enum StartupPage { Home, Discover, Library, LastTab }

public sealed record HomeCustomization
{
    // Keep the existing layout-dependent height until an explicit percentage is chosen.
    public int BannerHeight { get; init; } = -1;
    public string BannerSource { get; init; } = "automatic";
    public bool UseLogos { get; init; } = true;
    public bool ShowRatings { get; init; } = true;
    public bool ShowYear { get; init; } = true;
    public bool ShowRuntime { get; init; } = true;
    public bool ShowGenres { get; init; } = true;
    public bool ShowSynopsis { get; init; } = true;
    public TrailerPreview Previews { get; init; }
    public int PreviewDelayMs { get; init; } = 850;
    public NavigationStyle NavigationStyle { get; init; }
    public bool ExpandSidebar { get; init; }
    public StartupPage StartupPage { get; init; }
    public string Navigation { get; init; } = "Home,Discover,Library";
    public string Shortcuts { get; init; } = "";

    public static IReadOnlyList<string> ShortcutCommands { get; } = Array.AsReadOnly<string>(
        ["Home", "Discover", "Library", "Settings", "Downloads", "Calendar", "Collections"]);

    // Ctrl+F always opens the search box in the Windows title bar.
    public const string ShortcutLetters = "ABCDEGHIJKLMNOPQRSTUVWXYZ";

    // Stable keys in display order, with a leading minus for hidden rows. Keep
    // unavailable keys so an offline provider does not lose its position.
    public string Rows { get; init; } = "";

    public bool IsValid() =>
        BannerHeight is -1 or 0 or >= 10 and <= 100 && PreviewDelayMs is >= 0 and <= 30000 &&
        Enum.IsDefined(Previews) && Enum.IsDefined(NavigationStyle) && Enum.IsDefined(StartupPage) &&
        (BannerSource is "automatic" or "library" or "trending" || IsSource(BannerSource)) &&
        ValidNavigation() && ValidRows() && TryGetShortcuts(out _);

    public bool TryGetShortcuts(out Dictionary<string, char> bindings)
    {
        bindings = [];
        if (Shortcuts is not { Length: <= 100 }) return false;
        if (Shortcuts.Length == 0) return true;
        foreach (var pair in Shortcuts.Split(','))
        {
            if (pair.Length < 3 || pair[^2] != '=' || !ShortcutLetters.Contains(pair[^1])) return false;
            var name = pair[..^2];
            if (!ShortcutCommands.Contains(name) || bindings.ContainsValue(pair[^1]) || !bindings.TryAdd(name, pair[^1]))
                return false;
        }
        return true;
    }

    public HomeCustomization AssignShortcut(string name, char? letter)
    {
        if (!ShortcutCommands.Contains(name)) throw new ArgumentOutOfRangeException(nameof(name));
        if (letter.HasValue && !ShortcutLetters.Contains(letter.Value)) throw new ArgumentOutOfRangeException(nameof(letter));
        if (!TryGetShortcuts(out var bindings)) throw new InvalidOperationException("Invalid navigation shortcuts.");
        var prior = bindings.GetValueOrDefault(name);
        bindings.Remove(name);
        if (letter is char key)
        {
            if (bindings.FirstOrDefault(pair => pair.Value == key).Key is { } other)
            {
                if (prior == default) bindings.Remove(other);
                else bindings[other] = prior;
            }
            bindings[name] = key;
        }
        return this with { Shortcuts = string.Join(',', ShortcutCommands.Where(bindings.ContainsKey)
            .Select(command => $"{command}={bindings[command]}")) };
    }

    private bool ValidNavigation()
    {
        if (Navigation is not { Length: > 0 and <= 100 }) return false;
        var tabs = Navigation.Split(',');
        return tabs.Contains("Home") && tabs.Contains("Discover") && tabs.Contains("Library") &&
            tabs.Distinct().Count() == tabs.Length &&
            tabs.All(tab => tab is "Home" or "Discover" or "Library" or "Downloads" or "Calendar" or "Collections" or "Party");
    }

    private bool ValidRows()
    {
        if (Rows is not { Length: <= 32768 }) return false;
        if (Rows.Length == 0) return true;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Rows.Split(','))
        {
            var id = item.StartsWith('-') ? item[1..] : item;
            if (!seen.Add(id)) return false;
            if (id is "recent" or "upcoming" or "saved" or "tracked" or "downloads" or "unwatched") continue;
            if (!IsSource(id) && !Key(id, "genre-") && !Key(id, "view-")) return false;
        }
        return true;
    }

    private static bool IsSource(string? id) => Key(id, "catalog-") || Key(id, "folder-");
    private static bool Key(string? id, string prefix) => id != null && id.Length == prefix.Length + 32 &&
        id.StartsWith(prefix, StringComparison.Ordinal) && id.AsSpan(prefix.Length).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    public bool Includes(string row) => Rows.Split(',').Contains(row);

    public IEnumerable<T> Arrange<T>(IEnumerable<T> available, Func<T, string> key, bool includeHidden = false)
    {
        var remaining = available.DistinctBy(key).ToDictionary(key);
        foreach (var item in Rows.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var hidden = item.StartsWith('-');
            if (remaining.Remove(hidden ? item[1..] : item, out var row) && (!hidden || includeHidden))
                yield return row;
        }
        foreach (var row in remaining.Values) yield return row;
    }
}
