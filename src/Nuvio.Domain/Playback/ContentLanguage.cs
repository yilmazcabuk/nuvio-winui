using System.Collections.Frozen;
using System.Globalization;
using Nuvio.Domain.Settings;

namespace Nuvio.Domain.Playback;

public static class ContentLanguage
{
    // Project provider labels and media tags onto known codes before passing them to a player.
    private static readonly FrozenDictionary<string, string> Aliases = CreateAliases();

    public static string? Normalize(string? value)
    {
        if (value is not { Length: > 0 and <= 64 }) return null;
        var tag = value.Trim().Replace('_', '-');
        if (Aliases.TryGetValue(tag, out var known)) return known;
        var dash = tag.IndexOf('-');
        return dash is 2 or 3 && tag.Length - dash is 3 or 4 &&
            tag[(dash + 1)..].All(char.IsAsciiLetter) &&
            Aliases.TryGetValue(tag[..dash], out var primary) ? primary : null;
    }

    public static string? Resolve(string? language, string? country) =>
        Normalize(language) ?? (country?.Trim().ToLowerInvariant() switch
        {
            "jp" or "jpn" or "japan" => "ja",
            "kr" or "kor" or "korea" or "south korea" => "ko",
            "cn" or "chn" or "china" or "tw" or "twn" or "taiwan" => "zh",
            "fr" or "fra" or "france" => "fr",
            "de" or "deu" or "germany" => "de",
            "it" or "ita" or "italy" => "it",
            "es" or "esp" or "spain" => "es",
            "pt" or "prt" or "portugal" or "br" or "bra" or "brazil" => "pt",
            "ru" or "rus" or "russia" => "ru",
            "in" or "ind" or "india" => "hi",
            "tr" or "tur" or "turkey" => "tr",
            "pl" or "pol" or "poland" => "pl",
            "nl" or "nld" or "netherlands" => "nl",
            "se" or "swe" or "sweden" => "sv",
            "no" or "nor" or "norway" => "no",
            "dk" or "dnk" or "denmark" => "da",
            "fi" or "fin" or "finland" => "fi",
            "th" or "tha" or "thailand" => "th",
            "il" or "isr" or "israel" => "he",
            "cz" or "cze" or "czechia" or "czech republic" => "cs",
            "ro" or "rou" or "romania" => "ro",
            "hu" or "hun" or "hungary" => "hu",
            "ua" or "ukr" or "ukraine" => "uk",
            "gr" or "grc" or "greece" => "el",
            _ => null
        });

    private static FrozenDictionary<string, string> CreateAliases()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ger"] = "de", ["fre"] = "fr", ["cze"] = "cs", ["slo"] = "sk",
            ["chi"] = "zh", ["dut"] = "nl", ["gre"] = "el", ["rum"] = "ro",
            ["alb"] = "sq", ["arm"] = "hy", ["baq"] = "eu", ["bur"] = "my",
            ["geo"] = "ka", ["ice"] = "is", ["mac"] = "mk", ["may"] = "ms",
            ["per"] = "fa", ["wel"] = "cy", ["zh-Hans"] = "zh-CN", ["zh-Hant"] = "zh-TW"
        };
        foreach (var tag in PlaybackLanguages.Tags)
        {
            result[tag] = tag;
            if (tag.Length != 2) continue;
            var culture = CultureInfo.GetCultureInfo(tag);
            result.TryAdd(culture.ThreeLetterISOLanguageName, tag);
            result.TryAdd(culture.EnglishName, tag);
        }
        return result.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }
}
