namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    internal async Task HandoffAsync(Func<Task<bool>> launch)
    {
        if (_detached) return;
        CancelHold();
        bool resume = !_player.Snapshot.IsPaused;
        if (resume) _player.SetPaused(true);
        try
        {
            if (await launch()) resume = false;
        }
        finally
        {
            // The picker runs a nested message loop. Its owner may have closed while it was open.
            if (resume && !_detached) _player.SetPaused(false);
        }
    }
}
