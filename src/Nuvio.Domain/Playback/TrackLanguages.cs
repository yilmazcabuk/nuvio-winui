using Nuvio.Domain.Settings;

namespace Nuvio.Domain.Playback;

/// <summary>Ordered track choices captured when opening a player, independent of the media engine.</summary>
public sealed record TrackLanguages
{
    public string Audio { get; }
    public string Subtitles { get; }
    public string SecondaryAudio { get; }
    public string SecondarySubtitles { get; }
    public bool UseForcedSubtitles { get; }

    private string? OriginalLanguage { get; init; }

    public TrackLanguages ForContent(string? language) => this with { OriginalLanguage = ContentLanguage.Normalize(language) };

    public TrackLanguages(string audio, string subtitles, string secondaryAudio = "none",
        string secondarySubtitles = "none", bool useForcedSubtitles = true)
    {
        if (!PlaybackLanguages.IsAudio(audio)) throw new ArgumentException("Unsupported audio language.", nameof(audio));
        if (!PlaybackLanguages.IsSubtitle(subtitles)) throw new ArgumentException("Unsupported subtitle language.", nameof(subtitles));
        if (!PlaybackLanguages.IsSecondaryAudio(secondaryAudio))
            throw new ArgumentException("Unsupported secondary audio language.", nameof(secondaryAudio));
        if (!PlaybackLanguages.IsSecondarySubtitle(secondarySubtitles))
            throw new ArgumentException("Unsupported secondary subtitle language.", nameof(secondarySubtitles));
        UseForcedSubtitles = useForcedSubtitles;
        Audio = audio;
        Subtitles = subtitles;
        SecondaryAudio = secondaryAudio;
        SecondarySubtitles = secondarySubtitles;
    }

    public string? AudioTarget(string deviceLanguage) => Audio switch
    {
        "default" => null,
        "original" => OriginalLanguage ?? deviceLanguage,
        "device" => deviceLanguage,
        _ => Audio
    };

    public string? SubtitleTarget(string deviceLanguage) => Subtitles switch
    {
        "none" or "forced" => null,
        "device" => deviceLanguage,
        _ => Subtitles
    };

    public IReadOnlyList<string> AudioTargets(string deviceLanguage) => Targets(AudioTarget(deviceLanguage),
        SecondaryAudio == "original" ? OriginalLanguage ?? "none" : SecondaryAudio);
    public IReadOnlyList<string> SubtitleTargets(string deviceLanguage) => Targets(SubtitleTarget(deviceLanguage),
        SecondarySubtitles == "forced" || Subtitles == "forced" ? "none" : SecondarySubtitles);

    // An explicit fallback is usable even when the primary choice contributes no language.
    private static IReadOnlyList<string> Targets(string? primary, string secondary)
    {
        if (string.IsNullOrEmpty(primary)) return secondary == "none" ? [] : [secondary];
        return secondary == "none" || secondary.Equals(primary, StringComparison.OrdinalIgnoreCase)
            ? [primary] : [primary, secondary];
    }
}
