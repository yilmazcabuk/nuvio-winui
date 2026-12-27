namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    internal void NotifyLaunchFailure() => ShowMessage("Couldn’t open the selected player.");
    internal void NotifyUnavailable() => ShowMessage("No streams available for the next episode.");
}
