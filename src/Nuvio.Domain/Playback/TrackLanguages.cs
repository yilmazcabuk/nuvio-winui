using Nuvio.Domain.Settings;

namespace Nuvio.Domain.Playback;

/// <summary>Profile choices captured when opening a player. A null target means default audio or disabled subtitles.</summary>
public sealed record TrackLanguages
{
    public string Audio { get; }
    public string Subtitles { get; }

    public TrackLanguages(string audio, string subtitles)
    {
        if (!PlaybackLanguages.IsAudio(audio)) throw new ArgumentException("Unsupported audio language.", nameof(audio));
        if (!PlaybackLanguages.IsSubtitle(subtitles)) throw new ArgumentException("Unsupported subtitle language.", nameof(subtitles));
        Audio = audio;
        Subtitles = subtitles;
    }

    public string? AudioTarget(string deviceLanguage) => Audio switch
    {
        "default" => null,
        "device" => deviceLanguage,
        _ => Audio
    };

    public string? SubtitleTarget(string deviceLanguage) => Subtitles switch
    {
        "none" => null,
        "device" => deviceLanguage,
        _ => Subtitles
    };
}
