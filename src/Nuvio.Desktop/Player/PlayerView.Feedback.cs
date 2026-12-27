namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    internal void NotifyUnavailable() => ShowMessage("No streams available for the next episode.");
}
