using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Nuvio.Application.Localization;
using Nuvio.Application.Party;
using Nuvio.Desktop.Party;
using Nuvio.Domain.Playback;
using Nuvio.Domain.Party;

namespace Nuvio.Desktop.Player;

public sealed partial class PlayerView
{
    private PartySession? party;
    private PartyPanel? partyPanel;
    private ContentDialog? partyDialog;

    internal void EnableParty(PartyService service, PlaybackSession session)
    {
        if (PartyMedia.From(session) == null) return;
        party = service.Open(session, _player);
        WatchParty.Visibility = Visibility.Visible;
    }

    private async void ShowParty(object sender, RoutedEventArgs args)
    {
        if (_detached || party == null || partyDialog != null) return;
        if (partyPanel == null)
        {
            partyPanel = new PartyPanel(party);
            partyPanel.MicrophoneChanged += active => LiveMic.Visibility = VisibleWhen(active);
        }
        var styles = Microsoft.UI.Xaml.Application.Current.Resources;
        partyDialog = new ContentDialog
        {
            Style = (Style)styles["SystemSettingsDialog"],
            XamlRoot = XamlRoot,
            Title = new TextBlock { Text = UiStrings.Current[LabelKey.PartyTitle], Style = (Style)styles["DialogHeading"] },
            Content = partyPanel,
            CloseButtonText = UiStrings.Current[LabelKey.ActionBack]
        };
        try { await partyDialog.ShowDismissibleAsync(); }
        catch (System.Runtime.InteropServices.COMException) when (_detached) { }
        finally
        {
            // The panel and room outlive the dialog, but a destructive prompt belongs to this opening.
            partyPanel.CancelConfirmation();
            partyDialog.Content = null;
            partyDialog = null;
        }
    }

    private void MutePartyMic(object sender, RoutedEventArgs args) => partyPanel?.MuteMic();

    private bool TryPartyControl(bool? paused = null, long? position = null)
    {
        if (party?.Snapshot == null || partyPanel == null) return false;
        if (!party.CanControl) ShowMessage(UiStrings.Current[party.Connected ? LabelKey.PartyHostOnlyNote : LabelKey.PartyReconnecting]);
        else partyPanel.ChangePlayback(paused, position);
        return true;
    }

    private void CloseParty()
    {
        partyDialog?.Hide();
        if (partyPanel != null) partyPanel.Detach();
        else if (party != null) _ = party.DisposeAsync();
    }
}
