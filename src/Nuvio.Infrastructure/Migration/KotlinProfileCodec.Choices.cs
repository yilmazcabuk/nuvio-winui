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
        var navigation = Read(theme, "desktop_navigation_layout");
        var recent = Read(Store(Search), "recent_searches_enabled");
        var forced = Read(player, "subtitle_use_forced_subtitles");
        var audio = Read(player, "preferred_audio_language");
        var subtitles = Read(player, "preferred_subtitle_language");
        var secondaryAudio = Read(player, "secondary_preferred_audio_language");
        var secondarySubtitles = Read(player, "secondary_preferred_subtitle_language");
        hasChoices = selected != null || amoled != null || navigation != null || recent != null || audio != null ||
            subtitles != null || secondaryAudio != null || secondarySubtitles != null || forced != null;
        return defaults with
        {
            ColorTheme = selected != null && Themes.TryGetValue(selected, out var value) ? value : defaults.ColorTheme,
            Amoled = Flag(amoled, defaults.Amoled),
            DesktopNavigation = string.Equals(navigation, "Sidebar", StringComparison.OrdinalIgnoreCase)
                ? DesktopNavigationLayout.Sidebar : defaults.DesktopNavigation,
            RecentSearchesEnabled = Flag(recent, defaults.RecentSearchesEnabled),
            UseForcedSubtitles = Flag(forced, defaults.UseForcedSubtitles),
            PreferredAudioLanguage = Language(audio, PlaybackLanguages.Audio, defaults.PreferredAudioLanguage),
            PreferredSubtitleLanguage = Language(subtitles, PlaybackLanguages.Subtitles, defaults.PreferredSubtitleLanguage),
            SecondaryAudioLanguage = Language(secondaryAudio, PlaybackLanguages.SecondaryAudio, defaults.SecondaryAudioLanguage),
            SecondarySubtitleLanguage = Language(secondarySubtitles, PlaybackLanguages.SecondarySubtitles, defaults.SecondarySubtitleLanguage)
        };
    }

    private static void PatchChoices(Dictionary<string, byte[]> files, int slot, ProfileSettings before, ProfileSettings current)
    {
        bool removed = false;
        void Set(string name, string key, string? value)
        {
            var store = new JavaProperties(files.GetValueOrDefault(name) ?? []);
            var scoped = Scoped(key, slot);
            files[name] = value == null ? store.Remove(scoped) : store.Set(scoped, value);
            removed |= value == null;
        }

        static string? OptionalLanguage(string code) => code == "none" ? null : code.ToLowerInvariant();

        if (before.ColorTheme != current.ColorTheme) Set(Theme, "selected_theme", ThemeName(current.ColorTheme));
        if (before.Amoled != current.Amoled) Set(Theme, "amoled_enabled", FlagText(current.Amoled));
        if (before.DesktopNavigation != current.DesktopNavigation)
            Set(Theme, "desktop_navigation_layout", current.DesktopNavigation.ToString());
        if (before.RecentSearchesEnabled != current.RecentSearchesEnabled)
            Set(Search, "recent_searches_enabled", FlagText(current.RecentSearchesEnabled));
        if (before.UseForcedSubtitles != current.UseForcedSubtitles)
            Set(Player, "subtitle_use_forced_subtitles", FlagText(current.UseForcedSubtitles));
        if (before.PreferredAudioLanguage != current.PreferredAudioLanguage)
            Set(Player, "preferred_audio_language", current.PreferredAudioLanguage.ToLowerInvariant());
        if (before.PreferredSubtitleLanguage != current.PreferredSubtitleLanguage)
            Set(Player, "preferred_subtitle_language", current.PreferredSubtitleLanguage.ToLowerInvariant());
        if (before.SecondaryAudioLanguage != current.SecondaryAudioLanguage)
            Set(Player, "secondary_preferred_audio_language", OptionalLanguage(current.SecondaryAudioLanguage));
        if (before.SecondarySubtitleLanguage != current.SecondarySubtitleLanguage)
            Set(Player, "secondary_preferred_subtitle_language", OptionalLanguage(current.SecondarySubtitleLanguage));

        // Keep a minimal copy reimportable if an optional language was its only slot key.
        if (!removed) return;
        ReadChoices(new(slot, files), new(), out var hasChoices);
        if (!hasChoices && !files.Any(pair => pair.Key is Display or Library or Progress or Watched or Watching &&
            new JavaProperties(pair.Value).Read(Key(pair.Key, slot)) != null))
            Set(Player, "preferred_audio_language", current.PreferredAudioLanguage.ToLowerInvariant());
    }
}
