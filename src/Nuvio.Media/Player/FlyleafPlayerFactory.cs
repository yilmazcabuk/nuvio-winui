using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Media.Player;

public sealed class FlyleafPlayerFactory(TrackLanguages? languages = null, bool textCaptions = false) : IVideoPlayerFactory
{
    public IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage = null) =>
        new FlyleafPlayer(source, 1280, 720, start, languages: languages?.ForContent(originalLanguage),
            textCaptions: textCaptions);
}
