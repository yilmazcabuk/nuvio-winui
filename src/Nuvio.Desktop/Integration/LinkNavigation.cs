using Nuvio.Application.Library;
using Nuvio.Windows.Integration;

namespace Nuvio.Desktop.Home
{
    public sealed partial class ProviderDialog
    {
        internal void Prefill(string manifest) => Address.Text = manifest;
    }

    internal sealed partial class ProfileBrowser
    {
        // Wait for restore, modal dialogs and playback. Never interrupt another profile or auto-confirm.
        internal bool TryNavigate(AppLink link)
        {
            if (cancelled || busy || playback != null || overlay.Content != null ||
                !home.IsLoaded || !home.DialogClosed.IsCompleted) return false;
            switch (link.Kind)
            {
                case LinkKind.Downloads: ShowDownloads(); break;
                case LinkKind.Addon: RunAsync(() => ConfigureAsync(link.Value)); break;
                case LinkKind.Party: OpenParty(link.Value); break;
                case LinkKind.Details:
                    Inspect(new LibraryEntry(new(link.Value, link.MediaType, link.Value), null, null) { InLibrary = false });
                    break;
            }
            return true;
        }
    }
}

namespace Nuvio.Desktop.Party
{
    public sealed partial class PartyPanel
    {
        internal void Prefill(string invite) => Code.Text = invite;
    }
}
