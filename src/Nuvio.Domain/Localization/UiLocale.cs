namespace Nuvio.Domain.Localization;

/// <summary>Resource names available in the Windows build. English is the neutral fallback.</summary>
public static class UiLocale
{
    public static IReadOnlyList<string> Supported { get; } = Array.AsReadOnly<string>(
        ["en", "ar", "bg", "bn", "cs", "de", "el", "es", "fr", "he", "hr", "hu", "id", "it", "ja",
         "nb", "nl", "pl", "pt", "pt-BR", "ro", "ru", "sk", "ta", "tr", "uk", "ur", "vi", "zh", "zh-Hant"]);

    public static string Resolve(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return "en";
        var parts = tag.Trim().ToLowerInvariant().Split('-', '_');
        var language = parts[0] switch { "iw" => "he", "in" => "id", "no" => "nb", _ => parts[0] };
        // Script takes precedence over region. Ignore private-use and Unicode extensions.
        int region = parts.Length > 1 && parts[1].Length == 4 ? 2 : 1;
        var country = parts.Length > region ? parts[region] : "";
        if (language == "pt" && country == "br") return "pt-BR";
        if (language == "zh")
        {
            if (region == 2) return parts[1] == "hant" ? "zh-Hant" : "zh";
            if (country is "tw" or "hk" or "mo") return "zh-Hant";
        }
        return Supported.Contains(language) ? language : "en";
    }

    /// <summary>Integer count categories used by the imported captions.</summary>
    public static string Quantity(string locale, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return locale switch
        {
            "zh" or "zh-Hant" or "ja" or "id" or "vi" => "other",
            "he" when count == 2 => "two",
            "ar" => count switch
            {
                0 => "zero", 1 => "one", 2 => "two",
                _ when count % 100 is >= 3 and <= 10 => "few",
                _ when count % 100 is >= 11 => "many",
                _ => "other"
            },
            "pl" when count != 1 => count % 10 is >= 2 and <= 4 && count % 100 is not (>= 12 and <= 14)
                ? "few" : "many",
            "ru" or "uk" or "hr" => (count % 10) switch
            {
                1 when count % 100 != 11 => "one",
                >= 2 and <= 4 when count % 100 is not (>= 12 and <= 14) => "few",
                _ => locale == "hr" ? "other" : "many"
            },
            "ro" when count != 1 && (count == 0 || count % 100 is >= 1 and <= 19) => "few",
            "cs" or "sk" when count is >= 2 and <= 4 => "few",
            "fr" or "pt-BR" or "bn" when count == 0 => "one",
            "fr" or "it" or "es" or "pt" or "pt-BR" when count > 0 && count % 1_000_000 == 0 => "many",
            _ => count == 1 ? "one" : "other"
        };
    }
}
