using System.Text.Json;
using Nuvio.Application.Migration;
using Nuvio.Domain.Settings;

namespace Nuvio.Infrastructure.Migration;

public sealed partial class KotlinProfileCodec
{
    private const string Theme = "nuvio_theme_settings.properties";
    private const string Search = "nuvio_search_history.properties";
    private const string Player = "nuvio_player_settings.properties";

    private static string ThemeName(ProfileTheme theme) => JsonNamingPolicy.SnakeCaseUpper.ConvertName(theme.ToString());
    private static readonly Dictionary<string, ProfileTheme> Themes = Enum.GetValues<ProfileTheme>().ToDictionary(ThemeName);
    private static string Scoped(string key, int slot) => FormattableString.Invariant($"{key}_{slot}");
    private static string FlagText(bool value) => value ? "true" : "false";

    private static ProfileSettings ReadChoices(LegacyCopy source, ProfileSettings defaults, out bool hasChoices)
    {
        JavaProperties? Store(string name) => source.Files.TryGetValue(name, out var bytes) ? new(bytes) : null;
        string? Read(JavaProperties? store, string key)
        {
            var value = store?.Read(Scoped(key, source.Slot));
            // These exact keys are never sensitive in Kotlin. Refuse unfamiliar protected
            // envelopes rather than accidentally rewriting a protected preference as plaintext.
            if (value?.StartsWith("enc:dpapi:", StringComparison.OrdinalIgnoreCase) == true) throw ProtectionFailed();
            return value;
        }

        static bool Flag(string? text, bool fallback) => text switch
        {
            null => fallback, "true" => true, "false" => false, _ => throw InvalidPayload()
        };

        // Kotlin persists normalized codes such as pt-br and zh-tw. Use the canonical WinUI casing.
        static string Language(string? code, IReadOnlyList<string> choices, string fallback)
        {
            if (code == null) return fallback;
            var tag = code.Replace('_', '-');
            return choices.FirstOrDefault(choice => choice.Equals(tag, StringComparison.OrdinalIgnoreCase)) ?? fallback;
        }

        var theme = Store(Theme);
        var player = Store(Player);
        var selected = Read(theme, "selected_theme");
        var amoled = Read(theme, "amoled_enabled");
        var recent = Read(Store(Search), "recent_searches_enabled");
        var audio = Read(player, "preferred_audio_language");
        var subtitles = Read(player, "preferred_subtitle_language");
        hasChoices = selected != null || amoled != null || recent != null || audio != null || subtitles != null;
        return defaults with
        {
            ColorTheme = selected != null && Themes.TryGetValue(selected, out var value) ? value : defaults.ColorTheme,
            Amoled = Flag(amoled, defaults.Amoled),
            RecentSearchesEnabled = Flag(recent, defaults.RecentSearchesEnabled),
            PreferredAudioLanguage = Language(audio, PlaybackLanguages.Audio, defaults.PreferredAudioLanguage),
            PreferredSubtitleLanguage = Language(subtitles, PlaybackLanguages.Subtitles, defaults.PreferredSubtitleLanguage)
        };
    }

    private static void PatchChoices(Dictionary<string, byte[]> files, int slot, ProfileSettings before, ProfileSettings current)
    {
        void Set(string name, string key, string value)
        {
            var store = new JavaProperties(files.GetValueOrDefault(name) ?? []);
            files[name] = store.Set(Scoped(key, slot), value);
        }

        if (before.ColorTheme != current.ColorTheme) Set(Theme, "selected_theme", ThemeName(current.ColorTheme));
        if (before.Amoled != current.Amoled) Set(Theme, "amoled_enabled", FlagText(current.Amoled));
        if (before.RecentSearchesEnabled != current.RecentSearchesEnabled)
            Set(Search, "recent_searches_enabled", FlagText(current.RecentSearchesEnabled));
        if (before.PreferredAudioLanguage != current.PreferredAudioLanguage)
            Set(Player, "preferred_audio_language", current.PreferredAudioLanguage.ToLowerInvariant());
        if (before.PreferredSubtitleLanguage != current.PreferredSubtitleLanguage)
            Set(Player, "preferred_subtitle_language", current.PreferredSubtitleLanguage.ToLowerInvariant());
    }
}
