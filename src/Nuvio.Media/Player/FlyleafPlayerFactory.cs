using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Media.Player;

public sealed class FlyleafPlayerFactory(TrackLanguages? languages = null, bool textCaptions = false, bool muted = false,
    PlaybackPreferences? preferences = null) : IVideoPlayerFactory
{
    public IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage = null) =>
        Create(source, start, originalLanguage, paused: false, volume: null);

    public IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage, bool paused, double? volume) =>
        new FlyleafPlayer(source, 1280, 720, start, paused, volume: muted ? 0 : volume ?? 100, languages: languages?.ForContent(originalLanguage),
            textCaptions: textCaptions, preferences: preferences);
}
