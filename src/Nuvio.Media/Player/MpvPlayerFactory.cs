using Nuvio.Application.Playback;
using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Media.Player;

public sealed class MpvPlayerFactory(TrackLanguages? languages = null) : IVideoPlayerFactory
{
    public IVideoPlayer Create(string source, TimeSpan start, string? originalLanguage = null) =>
        new MpvPlayer(source, 1280, 720, start, languages: languages?.ForContent(originalLanguage));
}
