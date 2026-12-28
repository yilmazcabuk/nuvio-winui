using Nuvio.Application.Localization;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    internal void NotifyLaunchFailure() => ShowMessage(UiStrings.Current[LabelKey.WindowsPlayerLaunchFailed]);
}
