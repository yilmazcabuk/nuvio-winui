using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using Nuvio.Domain.Localization;

namespace Nuvio.Application.Localization;

/// <summary>Only UI labels are resources. Provider names, titles and user text stay as supplied.</summary>
public sealed partial class UiStrings(string? languageTag)
{
    private static readonly ResourceManager Resources = new("Nuvio.Application.Localization.Labels", typeof(UiStrings).Assembly);
    public static UiStrings Current { get; } = new(CultureInfo.CurrentUICulture.Name);
    public string Locale { get; } = UiLocale.Resolve(languageTag);
    public bool IsRightToLeft => CultureInfo.GetCultureInfo(Locale).TextInfo.IsRightToLeft;

    public static string LanguageName(string code)
    {
        var tag = code switch
        {
            "zh-CN" => "zh-Hans",
            "zh-TW" => "zh-Hant",
            "tl" => "fil",
            "pt" => "pt-PT",
            _ => code
        };
        try { return CultureInfo.GetCultureInfo(tag).DisplayName; }
        catch (CultureNotFoundException) { return code; }
    }

    private static string? Lookup(string locale, string key)
    {
        var culture = locale == "en" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(locale);
        return Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false)?.GetString(key);
    }

    public string this[LabelKey key] => Lookup(Locale, key.ToString()) ?? Lookup("en", key.ToString())
        ?? throw new ArgumentOutOfRangeException(nameof(key));

    public string? WatchStatus(string status) => status.Trim().ToLowerInvariant() switch
    {
        "watching" => this[LabelKey.LibraryStatusWatching],
        "plantowatch" or "plan to watch" or "plan_to_watch" or "plan-to-watch" => this[LabelKey.LibraryStatusPlanToWatch],
        "hold" or "onhold" or "on hold" or "on_hold" or "on-hold" => this[LabelKey.LibraryStatusOnHold],
        "completed" => this[LabelKey.LibraryStatusCompleted],
        "dropped" => this[LabelKey.LibraryStatusDropped],
        _ => null
    };

    public string Format(LabelKey key, params object[] values) =>
        Render(this[key], CultureInfo.GetCultureInfo(Locale), values);

    public string Count(CountKey key, int count)
    {
        // Fall back to another form of this translation first. A missing translation
        // must use English quantity rules too, e.g. Japanese "1 title".
        string? Form(string locale) => Lookup(locale, $"{key}_{UiLocale.Quantity(locale, count)}")
            ?? Lookup(locale, $"{key}_other");
        return Render(Form(Locale) ?? Form("en") ?? throw new ArgumentOutOfRangeException(nameof(key)),
            CultureInfo.GetCultureInfo(Locale), count);
    }

    [GeneratedRegex(@"%%|%(?:(\d+)\$)?[ds]", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    public static string Render(string pattern, CultureInfo culture, params object[] values)
    {
        int next = 0;
        return Placeholder().Replace(pattern, token =>
        {
            if (token.Value == "%%") return "%";
            var index = token.Groups[1].Success ? int.Parse(token.Groups[1].Value, CultureInfo.InvariantCulture) - 1 : next++;
            if ((uint)index >= values.Length) throw new FormatException("The translation needs a missing argument.");
            return Convert.ToString(values[index], culture) ?? "";
        });
    }
}
