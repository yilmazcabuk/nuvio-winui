namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    internal void PauseForHandoff()
    {
        if (_detached) return;
        CancelHold();
        _player.SetPaused(true);
    }
}
