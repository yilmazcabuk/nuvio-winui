using System.Globalization;
using System.Text.RegularExpressions;

namespace Nuvio.Domain.Accounts;

public sealed partial record AccountProfile(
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
    public string? Logo { get; init; }
    public string? Description { get; init; }
    public string? ReleaseInfo { get; init; }
    public string? OriginalLanguage { get; init; }
    public string? Runtime { get; init => field = NormalizeRuntime(value); }
    public float? ImdbRating { get; init; }
    public string[] Genres { get; init; } = [];
    public string? AddonBaseUrl { get; init; }
    public long AddedAt { get; init; }
    public string? Status { get; init; }
    public long StatusUpdatedAt { get; init; }

    // Fill only display fields. Keep the original name, identifiers and provider for playback and sync.
    public LibraryTitle FillPreview(LibraryTitle? other)
    {
        if (other == null || ReferenceEquals(this, other) || CatalogKey() is not { } key || other.CatalogKey() != key)
            return this;
        static string? Prefer(string? current, string? fallback) => string.IsNullOrWhiteSpace(current) ? fallback : current;

        return this with
        {
            Logo = Prefer(Logo, other.Logo),
            Status = Prefer(Status, other.Status),
            Description = Prefer(Description, other.Description),
            ReleaseInfo = Prefer(ReleaseInfo, other.ReleaseInfo),
            Runtime = Prefer(Runtime, other.Runtime),
            Genres = Genres.Length == 0 ? other.Genres : Genres,
            ImdbRating = ImdbRating is > 0 and <= 10 ? ImdbRating : other.ImdbRating
        };
    }

    // Keep the server's ContentType unchanged on the wire. Only the routing type is case-insensitive.
    public static string? NormalizeCatalogType(string? value)
    {
        var type = value.AsSpan().Trim();
        if (type.Equals("movie", StringComparison.OrdinalIgnoreCase)) return "movie";
        if (type.Equals("series", StringComparison.OrdinalIgnoreCase)) return "series";
        return null;
    }

    public string? CatalogType() => NormalizeCatalogType(ContentType);

    public (string Type, string Id)? CatalogKey() =>
        CatalogType() is { } type ? (type, ContentId) : null;

    private const RegexOptions RuntimeOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly Regex Colon = new(@"^([0-9]+)\s*:\s*([0-9]{1,2})$", RuntimeOptions);
    private static readonly Regex Hours = new(@"([0-9]+)\s*h", RuntimeOptions);
    private static readonly Regex Minutes = new(@"([0-9]+)\s*m", RuntimeOptions);

    // Catalogs use plain minutes, H:MM or labels such as "1 hour 33 minutes".
    private static string? NormalizeRuntime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var value = raw.Trim();
        long total;
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var plain))
            total = plain;
        else
        {
            var colon = Colon.Match(value);
            var hourPart = colon.Success ? colon.Groups[1] : Hours.Match(value).Groups[1];
            var minutePart = colon.Success ? colon.Groups[2] : Minutes.Match(value).Groups[1];
            var hasHours = int.TryParse(hourPart.Value, CultureInfo.InvariantCulture, out var hours);
            var hasMinutes = int.TryParse(minutePart.Value, CultureInfo.InvariantCulture, out var minutes);
            if (!hasHours && !hasMinutes || colon.Success && !hasHours) return value;
            total = hours * 60L + minutes;
        }
        return (total / 60, total % 60) switch
        {
            (0, 0) => null,
            (0, var m) => $"{m}m",
            (var h, 0) => $"{h}h",
            (var h, var m) => $"{h}h {m}m"
        };
    }
}
