using Nuvio.Application.Playback;
using Nuvio.Application.Player;

namespace Nuvio.Media.Player;

public sealed class MpvPlayerFactory : IVideoPlayerFactory
{
    public IVideoPlayer Create(string source, TimeSpan start) => new MpvPlayer(source, 1280, 720, start);
}
