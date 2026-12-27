using Nuvio.Application.Player;
using Nuvio.Domain.Playback;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    internal PlaybackSession? ShellSession { get; init; }
    internal PlaybackSnapshot ShellSnapshot => _detached ? default : _player.Snapshot;

    // Reuse the player's party permissions, input guards and reporting.
    internal void TrayPlayPause() { if (!_detached) TogglePlayback(); }
    internal void TrayJump(int seconds) { if (!_detached) Jump(seconds); }
}
